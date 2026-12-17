using System.ComponentModel;
using System.Diagnostics;
using CrispMirror.Core.Models;

namespace CrispMirror.Core.Services;

/// <summary>一次 ADB 命令的文本结果。</summary>
public sealed record AdbCommandResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Success => ExitCode == 0;
}

/// <summary>一次设备扫描的结果；Error 非空表示 ADB 本身未能完成扫描。</summary>
public sealed record DeviceScanResult(IReadOnlyList<DeviceInfo> Devices, string? Error);

/// <summary>调用内置 ADB 完成设备扫描、详情读取和截屏。</summary>
public sealed class AdbService
{
    private readonly string _adbPath;

    public AdbService(string adbPath)
    {
        if (string.IsNullOrWhiteSpace(adbPath))
        {
            throw new ArgumentException("ADB path is required.", nameof(adbPath));
        }

        _adbPath = adbPath;
    }

    public string AdbPath => _adbPath;

    public async Task<AdbCommandResult> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _adbPath,
            WorkingDirectory = Path.GetDirectoryName(_adbPath) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return new AdbCommandResult(-1, string.Empty, "无法启动 ADB 进程。");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new AdbCommandResult(-1, string.Empty, $"无法启动 ADB：{ex.Message}");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout ?? TimeSpan.FromSeconds(15));
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            var timedOutStdout = await AwaitTextAsync(stdoutTask).ConfigureAwait(false);
            var timedOutStderr = await AwaitTextAsync(stderrTask).ConfigureAwait(false);
            return new AdbCommandResult(-124, timedOutStdout, AppendError(timedOutStderr, "ADB 命令执行超时。"));
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return new AdbCommandResult(process.ExitCode, stdout, stderr);
    }

    public async Task<DeviceScanResult> ScanAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(new[] { "devices", "-l" }, TimeSpan.FromSeconds(8), cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return new DeviceScanResult(Array.Empty<DeviceInfo>(), BuildCommandError(result));
        }

        return new DeviceScanResult(DeviceOutputParser.ParseDevices(result.StandardOutput), null);
    }

    public async Task<DeviceInfo> EnrichAsync(DeviceInfo device, CancellationToken cancellationToken = default)
    {
        if (!device.IsReady)
        {
            return device;
        }

        var result = await RunAsync(
            new[] { "-s", device.Serial, "shell", DeviceOutputParser.DetailScript },
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? DeviceOutputParser.ApplyDetails(device, result.StandardOutput)
            : device;
    }

    public async Task<string> CaptureScreenshotAsync(
        DeviceInfo device,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (!device.IsReady)
        {
            throw new InvalidOperationException("手机尚未授权，无法截图。");
        }

        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException("截图路径缺少目录。", nameof(filePath));
        Directory.CreateDirectory(directory);
        var tempPath = fullPath + ".partial";

        var startInfo = new ProcessStartInfo
        {
            FileName = _adbPath,
            WorkingDirectory = Path.GetDirectoryName(_adbPath) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-s", device.Serial, "exec-out", "screencap", "-p" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            try
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException("无法启动 ADB 截图进程。");
                }
            }
            catch (Exception ex) when (ex is Win32Exception or IOException)
            {
                throw new InvalidOperationException($"无法启动 ADB 截图进程：{ex.Message}", ex);
            }

            var stderrTask = process.StandardError.ReadToEndAsync();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                await using (var stream = new FileStream(
                    tempPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    65536,
                    FileOptions.Asynchronous))
                {
                    await process.StandardOutput.BaseStream
                        .CopyToAsync(stream, 65536, timeoutCts.Token)
                        .ConfigureAwait(false);
                }

                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                throw new TimeoutException("手机截图超时，请重试。");
            }

            var error = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                var detail = LastUsefulLine(error) ?? $"ADB 退出代码 {process.ExitCode}";
                throw new InvalidOperationException($"手机截图失败：{detail}");
            }

            if (!HasPngHeader(tempPath))
            {
                var detail = LastUsefulLine(error) ?? "手机返回的不是有效 PNG 图像。";
                throw new InvalidOperationException($"手机截图失败：{detail}");
            }

            File.Move(tempPath, fullPath, overwrite: true);
            return fullPath;
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static string BuildCommandError(AdbCommandResult result)
    {
        var detail = LastUsefulLine(result.StandardError) ?? LastUsefulLine(result.StandardOutput);
        return detail is null
            ? $"ADB 检测失败（退出代码 {result.ExitCode}）。"
            : $"ADB 检测失败（退出代码 {result.ExitCode}）：{detail}";
    }

    private static string? LastUsefulLine(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();
        return lines.Length == 0 ? null : lines[^1];
    }

    private static bool HasPngHeader(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < 8)
        {
            return false;
        }

        Span<byte> header = stackalloc byte[8];
        return stream.Read(header) == 8
            && header.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    }

    private static string AppendError(string previous, string extra) =>
        string.IsNullOrWhiteSpace(previous) ? extra : $"{previous.TrimEnd()}\n{extra}";

    private static async Task<string> AwaitTextAsync(Task<string> task)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return string.Empty;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process already exited between the check and Kill.
        }
        catch (Win32Exception)
        {
            // The process exited or cannot be signalled; the caller reports the command outcome.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover partial screenshot is harmless and never presented as a successful capture.
        }
    }
}
