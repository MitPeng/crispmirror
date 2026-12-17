using System.Diagnostics;
using System.IO.Compression;
using CrispMirror.Core.Models;
using CrispMirror.Core.Services;

namespace CrispMirror.Tests;

public sealed class BackendAndAdbIntegrationTests
{
    private static string ArchivePath => Path.Combine(AppContext.BaseDirectory, "Assets", "scrcpy-win64-v5.1.zip");

    private static async Task<(BackendPaths Paths, string Root)> ExtractBackendAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "CrispMirror.Tests", Guid.NewGuid().ToString("N"));
        await using var archive = File.OpenRead(ArchivePath);
        var paths = await BackendManager.EnsureAsync(archive, root, "5.1");
        return (paths, root);
    }

    [Fact]
    public async Task EmbeddedArchive_ExtractsOfficialBinariesAndReadyMarker()
    {
        var root = Path.Combine(Path.GetTempPath(), "CrispMirror.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            await using var archive = File.OpenRead(ArchivePath);
            var paths = await BackendManager.EnsureAsync(archive, root, "5.1");

            Assert.True(File.Exists(paths.ScrcpyPath));
            Assert.True(File.Exists(paths.AdbPath));
            Assert.True(File.Exists(Path.Combine(paths.RootDirectory, "scrcpy-server")));
            Assert.True(File.Exists(Path.Combine(paths.RootDirectory, "SDL3.dll")));
            Assert.True(File.Exists(Path.Combine(paths.RootDirectory, "LICENSE.txt")));
            Assert.True(BackendManager.IsReady(paths.RootDirectory, "5.1"));
            Assert.False(BackendManager.IsReady(paths.RootDirectory, "9.9"));

            var markerTime = File.GetLastWriteTimeUtc(Path.Combine(paths.RootDirectory, ".ready"));
            await using var secondArchive = File.OpenRead(ArchivePath);
            var second = await BackendManager.EnsureAsync(secondArchive, root, "5.1");
            Assert.Equal(paths.RootDirectory, second.RootDirectory);
            Assert.Equal(markerTime, File.GetLastWriteTimeUtc(Path.Combine(second.RootDirectory, ".ready")));
            Assert.Single(Directory.GetDirectories(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EnsureAsync_RejectsArchiveEntryEscapingInstallRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "CrispMirror.Tests", Guid.NewGuid().ToString("N"));
        var escapePath = Path.Combine(Path.GetDirectoryName(root)!, "escaped.txt");
        try
        {
            await using var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = archive.CreateEntry("../escaped.txt");
                await using var writer = new StreamWriter(entry.Open());
                await writer.WriteAsync("should never be written");
            }

            stream.Position = 0;
            await Assert.ThrowsAsync<InvalidOperationException>(() => BackendManager.EnsureAsync(stream, root, "1.0"));
            Assert.False(File.Exists(escapePath));
            Assert.False(Directory.Exists(Path.Combine(root, "scrcpy-1.0")));
        }
        finally
        {
            if (File.Exists(escapePath))
            {
                File.Delete(escapePath);
            }

            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task BundledAdbAndScrcpy_ReportExpectedVersions()
    {
        var (paths, root) = await ExtractBackendAsync();
        try
        {
            var adb = new AdbService(paths.AdbPath);
            var adbVersion = await adb.RunAsync(new[] { "version" }, TimeSpan.FromSeconds(10));
            Assert.Equal(0, adbVersion.ExitCode);
            Assert.Contains("Android Debug Bridge", adbVersion.StandardOutput);
            Assert.Contains("37.0.4", adbVersion.StandardOutput);

            var scrcpyVersion = await RunTextAsync(paths.ScrcpyPath, new[] { "--version" }, paths.RootDirectory);
            Assert.Equal(0, scrcpyVersion.ExitCode);
            Assert.Contains("scrcpy 5.1", scrcpyVersion.Output);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task GeneratedDefaultArguments_AreAcceptedByBundledScrcpyParser()
    {
        var (paths, root) = await ExtractBackendAsync();
        try
        {
            var device = new DeviceInfo("QP-NOT-CONNECTED", AdbDeviceState.Device, "device", "Test Phone", "14", 34);
            var plan = ScrcpyCommandBuilder.Build(device, new AppSettings());
            var result = await RunTextAsync(
                paths.ScrcpyPath,
                plan.Arguments.Concat(new[] { "--pause-on-exit=false" }).ToArray(),
                paths.RootDirectory,
                ("ADB", paths.AdbPath));

            Assert.Equal(1, result.ExitCode);
            Assert.DoesNotContain("Unknown option", result.Output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Unrecognized option", result.Output, StringComparison.OrdinalIgnoreCase);
            var reportedMissingDevice = result.Output.Contains("QP-NOT-CONNECTED", StringComparison.OrdinalIgnoreCase)
                || result.Output.Contains("Could not find any ADB device", StringComparison.OrdinalIgnoreCase);
            Assert.True(reportedMissingDevice, $"Expected a missing-device ADB failure, got:\n{result.Output}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AdbScan_ReturnsResultWithoutCommandError()
    {
        var (paths, root) = await ExtractBackendAsync();
        try
        {
            var scan = await new AdbService(paths.AdbPath).ScanAsync();
            Assert.Null(scan.Error);
            Assert.NotNull(scan.Devices);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AdbService_ReportsLaunchFailureInsteadOfThrowing()
    {
        var service = new AdbService(Path.Combine(Path.GetTempPath(), "no-such-adb-" + Guid.NewGuid().ToString("N") + ".exe"));

        var result = await service.RunAsync(new[] { "version" });

        Assert.Equal(-1, result.ExitCode);
        Assert.Contains("无法启动 ADB", result.StandardError);
    }

    private static async Task<(int ExitCode, string Output)> RunTextAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        (string Key, string Value)? environment = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            startInfo.Environment[environment.Value.Key] = environment.Value.Value;
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start process.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await stdout) + "\n" + (await stderr));
    }
}
