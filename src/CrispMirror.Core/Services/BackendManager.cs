using System.IO.Compression;

namespace CrispMirror.Core.Services;

/// <summary>解包后可执行文件与配套 license 的绝对路径。</summary>
public sealed record BackendPaths(
    string RootDirectory,
    string ScrcpyPath,
    string AdbPath,
    string Version);

/// <summary>首次运行时把嵌入的官方 scrcpy 归档释放到本机应用数据目录。</summary>
public static class BackendManager
{
    private const string ReadyMarker = ".ready";

    public static async Task<BackendPaths> EnsureAsync(
        Stream archiveStream,
        string installRoot,
        string version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        if (string.IsNullOrWhiteSpace(installRoot))
        {
            throw new ArgumentException("Backend install root is required.", nameof(installRoot));
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            throw new ArgumentException("Backend version is required.", nameof(version));
        }

        var root = Path.GetFullPath(installRoot);
        var target = Path.GetFullPath(Path.Combine(root, $"scrcpy-{version}"));
        if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Backend target escaped the install root.");
        }

        if (IsReady(target, version))
        {
            return CreatePaths(target, version);
        }

        Directory.CreateDirectory(root);
        var staging = target + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await Task.Run(
                () =>
                {
                    Directory.CreateDirectory(staging);
                    using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
                    foreach (var entry in archive.Entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var destination = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                        if (!destination.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException($"Archive entry escaped staging directory: {entry.FullName}");
                        }

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destination);
                            continue;
                        }

                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        entry.ExtractToFile(destination, overwrite: true);
                    }

                    File.WriteAllText(Path.Combine(staging, ReadyMarker), version);
                },
                cancellationToken).ConfigureAwait(false);

            if (Directory.Exists(target))
            {
                if (IsReady(target, version))
                {
                    return CreatePaths(target, version);
                }

                Directory.Delete(target, recursive: true);
            }

            Directory.Move(staging, target);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }

        if (!IsReady(target, version))
        {
            throw new InvalidOperationException("The embedded mirroring engine is incomplete after extraction.");
        }

        return CreatePaths(target, version);
    }

    public static bool IsReady(string directory, string version)
    {
        var marker = Path.Combine(directory, ReadyMarker);
        if (!File.Exists(marker) || !string.Equals(File.ReadAllText(marker).Trim(), version, StringComparison.Ordinal))
        {
            return false;
        }

        var requiredFiles = new[] { "scrcpy.exe", "adb.exe", "scrcpy-server", "SDL3.dll", "AdbWinApi.dll", "LICENSE.txt" };
        return requiredFiles.All(file => new FileInfo(Path.Combine(directory, file)) is { Exists: true, Length: > 0 });
    }

    private static BackendPaths CreatePaths(string root, string version) => new(
        root,
        Path.Combine(root, "scrcpy.exe"),
        Path.Combine(root, "adb.exe"),
        version);

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A stale staging directory cannot be executed and is cleaned on the next successful extraction.
        }
    }
}
