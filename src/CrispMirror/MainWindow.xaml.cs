using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrispMirror.Core.Models;
using CrispMirror.Core.Services;
using CrispMirror.Infrastructure;

namespace CrispMirror;

public partial class MainWindow : Window
{
    private sealed record DeviceChoice(string Serial, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly SolidColorBrush TopNeutral = MakeBrush("#6B7C93");
    private static readonly SolidColorBrush TopBlue = MakeBrush("#1677FF");
    private static readonly SolidColorBrush TopGreen = MakeBrush("#0D9B75");
    private static readonly SolidColorBrush TopAmber = MakeBrush("#D18A0D");
    private static readonly SolidColorBrush TopRed = MakeBrush("#D8494F");
    private static readonly SolidColorBrush EngineReadyBrush = MakeBrush("#34D399");
    private static readonly SolidColorBrush EngineBusyBrush = MakeBrush("#F4C15D");
    private static readonly SolidColorBrush EngineErrorBrush = MakeBrush("#F58585");
    private static readonly SolidColorBrush ActiveCardBorder = MakeBrush("#9DCBFF");
    private static readonly SolidColorBrush ActiveCardBackground = MakeBrush("#FBFDFF");

    private readonly PreviewOptions? _preview;
    private readonly DispatcherTimer _deviceTimer;
    private readonly DispatcherTimer _sessionTimer;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly List<DeviceInfo> _devices = new();
    private readonly List<DeviceInfo> _readyDevices = new();
    private readonly List<DeviceChoice> _deviceChoices = new();
    private readonly Dictionary<string, (DeviceInfo Device, DateTimeOffset UpdatedAt)> _detailCache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenReadySerials = new(StringComparer.Ordinal);
    private readonly HashSet<string> _h265UnsupportedSerials = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _sessionLogs = new();

    private AppSettings _settings = new();
    private BackendPaths? _backend;
    private AdbService? _adb;
    private DeviceInfo? _selectedDevice;
    private DeviceInfo? _activeDevice;
    private ScrcpyLaunchPlan? _activePlan;
    private Process? _mirrorProcess;
    private string _deviceChoicesSignature = string.Empty;
    private string _lastDiagnostic = string.Empty;
    private string? _lastReportedAdbError;
    private int _sessionId;
    private int _manualStopSessionId = -1;
    private DateTimeOffset _sessionStartedAt;
    private bool _activeIsFallback;
    private bool _previewMirroring;
    private bool _engineReady;
    private bool _isInitializingEngine;
    private bool _isScanning;
    private bool _isStarting;
    private bool _isStopping;
    private bool _loadingUi = true;
    private bool _syncingDevicePicker;
    private bool _closing;
    private bool _allowClose;
    private bool _showScanningOnNextScan;

    public MainWindow() : this(null)
    {
    }

    internal MainWindow(PreviewOptions? preview)
    {
        _preview = preview;
        InitializeComponent();

        _deviceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _deviceTimer.Tick += DeviceTimer_Tick;
        _sessionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _sessionTimer.Tick += SessionTimer_Tick;
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            PersistSettings();
        };
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastHost.Visibility = Visibility.Collapsed;
        };

        SourceInitialized += (_, _) => NativeMethods.EnableRoundedCorners(this);
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
        StateChanged += MainWindow_StateChanged;
        PreviewKeyDown += MainWindow_PreviewKeyDown;

        if (_preview is not null)
        {
            Width = _preview.Width;
            Height = _preview.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = 24;
            Top = 24;
            ShowInTaskbar = false;
            ShowActivated = false;
        }
        else
        {
            var workArea = SystemParameters.WorkArea;
            Width = Math.Min(1240, Math.Max(MinWidth, workArea.Width - 56));
            Height = Math.Min(820, Math.Max(MinHeight, workArea.Height - 56));
        }

        // XAML SelectedIndex/IsChecked initialization is complete; later updates
        // are user actions or guarded calls to ApplySettingsToControls.
        _loadingUi = false;
    }

    private bool IsMirroringNow => _mirrorProcess is not null || _previewMirroring;

    private static SolidColorBrush MakeBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings = _preview is null ? SettingsStore.Load(AppPaths.SettingsFile) : new AppSettings();
            ApplySettingsToControls();
            if (_preview is not null)
            {
                await RunPreviewAsync(_preview);
                return;
            }

            AppLog.Info("Main window loaded.");
            await InitializeApplicationAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Unhandled error during window initialization", ex);
            if (_preview is not null)
            {
                _allowClose = true;
                _closing = true;
                Close();
                return;
            }

            ShowErrorOverlay(
                "程序初始化失败",
                "清屏投屏没有完成启动。请关闭程序后重新打开；如果仍然失败，请查看运行日志。",
                ex.ToString());
        }
    }

    private async Task InitializeApplicationAsync()
    {
        if (_isInitializingEngine || _closing)
        {
            return;
        }

        _isInitializingEngine = true;
        _engineReady = false;
        SetEngineStatus("busy", "正在准备投屏引擎…");
        SetTopStatus("正在准备引擎", TopBlue);
        ScanningHintText.Text = "正在释放内置的高清投屏引擎，仅首次需要几秒…";
        ShowOnlyPanel(ScanningPanel);
        UpdateSectionAvailability();

        try
        {
            using var archive = Assembly.GetExecutingAssembly().GetManifestResourceStream(AppPaths.BackendResourceName)
                ?? throw new InvalidOperationException("找不到内置的投屏引擎资源。");
            var paths = await BackendManager.EnsureAsync(
                archive,
                AppPaths.BackendRoot,
                AppPaths.BackendVersion,
                _lifetimeCts.Token);
            _backend = paths;
            _adb = new AdbService(paths.AdbPath);
            _engineReady = true;
            AppLog.Info($"Backend ready: scrcpy {paths.Version} at {paths.RootDirectory}");
            SetEngineStatus("ready", "投屏引擎已就绪");
            ScanningHintText.Text = "正在寻找已连接的手机…";
            if (!_deviceTimer.IsEnabled)
            {
                _deviceTimer.Start();
            }

            if (!_sessionTimer.IsEnabled)
            {
                _sessionTimer.Start();
            }

            _showScanningOnNextScan = false;
            await ScanDevicesAsync();
        }
        catch (OperationCanceledException)
        {
            // Closing the window cancels startup work.
        }
        catch (Exception ex)
        {
            AppLog.Error("Backend initialization failed", ex);
            _engineReady = false;
            _adb = null;
            SetEngineStatus("error", "投屏引擎准备失败");
            SetTopStatus("投屏引擎不可用", TopRed);
            ShowOnlyPanel(EmptyPanel);
            ShowErrorOverlay(
                "投屏引擎没有准备好",
                "无法释放内置投屏组件。请确认系统盘有可用空间，并检查安全软件是否拦截了本应用释放的文件。处理后点击右上角“重新检测”重试。",
                ex.Message);
        }
        finally
        {
            _isInitializingEngine = false;
            UpdateSectionAvailability();
        }
    }

    private void DeviceTimer_Tick(object? sender, EventArgs e)
    {
        if (_closing || _adb is null)
        {
            return;
        }

        _ = ScanDevicesAsync();
    }

    private async Task ScanDevicesAsync()
    {
        if (_adb is null || _isScanning || _closing)
        {
            return;
        }

        _isScanning = true;
        var showScanning = _showScanningOnNextScan;
        _showScanningOnNextScan = false;
        try
        {
            if (showScanning && !IsMirroringNow)
            {
                ScanningHintText.Text = "正在寻找已连接的手机…";
                ShowOnlyPanel(ScanningPanel);
                DeviceCardSubtitle.Text = "正在检测";
                SetTopStatus("正在检测手机", TopBlue);
            }

            var scan = await _adb.ScanAsync(_lifetimeCts.Token);
            if (scan.Error is not null)
            {
                HandleScanError(scan.Error);
                return;
            }

            _lastReportedAdbError = null;
            var enriched = new List<DeviceInfo>();
            var now = DateTimeOffset.UtcNow;
            foreach (var listed in scan.Devices)
            {
                if (!listed.IsReady)
                {
                    enriched.Add(listed);
                    continue;
                }

                if (_detailCache.TryGetValue(listed.Serial, out var cached)
                    && now - cached.UpdatedAt < TimeSpan.FromSeconds(25))
                {
                    enriched.Add(cached.Device with
                    {
                        State = listed.State,
                        RawState = listed.RawState,
                        Model = listed.Model ?? cached.Device.Model,
                    });
                }
                else
                {
                    var detailed = await _adb.EnrichAsync(listed, _lifetimeCts.Token);
                    _detailCache[listed.Serial] = (detailed, DateTimeOffset.UtcNow);
                    enriched.Add(detailed);
                }
            }

            if (_closing)
            {
                return;
            }

            var presentSerials = enriched.Select(device => device.Serial).ToHashSet(StringComparer.Ordinal);
            foreach (var stale in _detailCache.Keys.Where(serial => !presentSerials.Contains(serial)).ToArray())
            {
                _detailCache.Remove(stale);
            }

            ApplyScannedDevices(enriched);
        }
        catch (OperationCanceledException)
        {
            // Closing the window cancels the scan.
        }
        catch (Exception ex)
        {
            AppLog.Error("Device scan failed", ex);
            HandleScanError(ex.Message);
        }
        finally
        {
            _isScanning = false;
        }
    }

    private void HandleScanError(string error)
    {
        AppLog.Error($"ADB device scan failed: {error}");
        if (_closing || IsMirroringNow)
        {
            return;
        }

        UpdateDevicePresentation();
        SetTopStatus("ADB 检测异常", TopRed);
        if (string.Equals(_lastReportedAdbError, error, StringComparison.Ordinal))
        {
            return;
        }

        _lastReportedAdbError = error;
        ShowErrorOverlay(
            "设备检测暂时失败",
            "内置 ADB 没有返回设备列表。请重新插拔数据线，或点击右上角“重新检测”。",
            error);
    }

    private void ApplyScannedDevices(IReadOnlyList<DeviceInfo> devices)
    {
        _devices.Clear();
        _devices.AddRange(devices);
        _readyDevices.Clear();
        _readyDevices.AddRange(devices.Where(device => device.IsReady));

        var currentReadySerials = _readyDevices.Select(device => device.Serial).ToHashSet(StringComparer.Ordinal);
        var newlyReadySerials = currentReadySerials.Where(serial => !_seenReadySerials.Contains(serial)).ToHashSet(StringComparer.Ordinal);
        _seenReadySerials.IntersectWith(currentReadySerials);

        var previousSerial = _selectedDevice?.Serial;
        _selectedDevice = _readyDevices.FirstOrDefault(device => device.Serial == _settings.LastDeviceSerial)
            ?? _readyDevices.FirstOrDefault(device => device.Serial == previousSerial)
            ?? _readyDevices.FirstOrDefault()
            ?? _devices.FirstOrDefault(device => device.Serial == previousSerial)
            ?? _devices.FirstOrDefault();

        UpdateDevicePresentation();

        if (_preview is null
            && !IsMirroringNow
            && !_isStarting
            && _settings.AutoMirror
            && newlyReadySerials.Count > 0)
        {
            var autoTarget = _readyDevices.FirstOrDefault(device =>
                    newlyReadySerials.Contains(device.Serial) && device.Serial == _settings.LastDeviceSerial)
                ?? _readyDevices.FirstOrDefault(device => newlyReadySerials.Contains(device.Serial));
            if (autoTarget is not null)
            {
                _ = StartMirrorAsync(autoTarget, autoStarted: true);
            }
        }
    }

    private Task StartMirrorAsync(DeviceInfo device, bool autoStarted = false)
    {
        if (_isStarting || IsMirroringNow || !_engineReady || _backend is null || !device.IsReady)
        {
            return Task.CompletedTask;
        }

        _isStarting = true;
        _selectedDevice = device;
        _settings.LastDeviceSerial = device.Serial;
        MarkSettingsDirty();
        UpdateDevicePresentation();
        try
        {
            var requestedCodec = ResolveInitialCodecFor(device);
            var plan = ScrcpyCommandBuilder.Build(device, _settings, requestedCodec);
            var isFallback = requestedCodec == CodecPreference.H264 && _settings.VideoCodec == CodecPreference.Auto;
            StartMirrorCore(plan, device, isFallback, autoStarted);
        }
        catch (Exception ex)
        {
            _isStarting = false;
            AppLog.Error("Failed to start scrcpy", ex);
            UpdateDevicePresentation();
            ShowErrorOverlay(
                "无法开始投屏",
                "投屏进程未能启动。请确认手机仍保持连接，然后重试。",
                ex.Message);
        }

        return Task.CompletedTask;
    }

    private CodecPreference ResolveInitialCodecFor(DeviceInfo device)
    {
        if (_settings.VideoCodec == CodecPreference.H264)
        {
            return CodecPreference.H264;
        }

        if (_settings.VideoCodec == CodecPreference.Auto && _h265UnsupportedSerials.Contains(device.Serial))
        {
            return CodecPreference.H264;
        }

        return CodecPreference.H265;
    }

    private void StartMirrorCore(ScrcpyLaunchPlan plan, DeviceInfo device, bool isFallback, bool autoStarted)
    {
        if (_backend is null)
        {
            throw new InvalidOperationException("投屏引擎尚未就绪。");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _backend.ScrcpyPath,
            WorkingDirectory = _backend.RootDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in plan.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["ADB"] = _backend.AdbPath;
        var sessionId = ++_sessionId;
        while (_sessionLogs.TryDequeue(out _))
        {
            // Start each session with an empty diagnostic buffer.
        }

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, args) => OnMirrorLine(sessionId, args.Data);
        process.ErrorDataReceived += (_, args) => OnMirrorLine(sessionId, args.Data);
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("无法启动 scrcpy 进程。");
            }
        }
        catch
        {
            process.Dispose();
            throw;
        }

        try
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (InvalidOperationException)
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    AppLog.Error("Failed to stop scrcpy after output reader failure", ex);
                }

                process.Dispose();
                throw;
            }

            // A very fast encoder failure can exit before asynchronous readers attach.
            // The exit monitor still classifies the failure and can retry with H.264.
        }

        _mirrorProcess = process;
        _activePlan = plan;
        _activeDevice = device;
        _activeIsFallback = isFallback;
        _sessionStartedAt = DateTimeOffset.Now;
        _manualStopSessionId = -1;
        _isStopping = false;
        _isStarting = false;
        _sessionTimer.Start();

        AppLog.Info(
            $"Starting mirror session {sessionId}: serial={device.Serial}, codec={plan.Codec}, " +
            $"auto={autoStarted}, fallback={isFallback}, args={string.Join(' ', plan.Arguments)}");

        ApplyMirroringPresentation();
        UpdateDevicePresentation();
        _ = MonitorMirrorExitAsync(sessionId, process);
        _ = MaybeMinimizeForMirrorAsync(sessionId);

        if (isFallback)
        {
            ShowToast("H.265 不可用，已切换为 H.264，分辨率与码率保持不变");
        }
    }

    private void OnMirrorLine(int sessionId, string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        if (sessionId == Volatile.Read(ref _sessionId))
        {
            _sessionLogs.Enqueue(line);
            while (_sessionLogs.Count > 400 && _sessionLogs.TryDequeue(out _))
            {
                // Keep only the most recent diagnostics for the active session.
            }
        }

        AppLog.Info($"[scrcpy:{sessionId}] {line}");
    }

    private async Task MonitorMirrorExitAsync(int sessionId, Process process)
    {
        var exitCode = -1;
        try
        {
            await process.WaitForExitAsync();
            await Task.Delay(150);
            exitCode = process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            return;
        }

        if (!_closing)
        {
            HandleMirrorExit(sessionId, process, exitCode);
        }
    }

    private void HandleMirrorExit(int sessionId, Process process, int exitCode)
    {
        if (_closing || _preview is not null || sessionId != _sessionId || !ReferenceEquals(process, _mirrorProcess))
        {
            return;
        }

        var logs = _sessionLogs.ToArray();
        var plan = _activePlan;
        var device = _activeDevice;
        var wasManual = _manualStopSessionId == sessionId;

        _mirrorProcess = null;
        _activePlan = null;
        _activeDevice = null;
        _activeIsFallback = false;
        _sessionTimer.Stop();
        _isStopping = false;
        _isStarting = false;
        try
        {
            process.Dispose();
        }
        catch (InvalidOperationException)
        {
            // Process disposal is best-effort after exit.
        }

        AppLog.Info($"Mirror session {sessionId} exited with code {exitCode} (manual={wasManual}).");

        var shouldFallback = !wasManual
            && plan is not null
            && device is not null
            && _settings.VideoCodec == CodecPreference.Auto
            && plan.Codec == CodecPreference.H265
            && MirrorErrorInterpreter.ShouldFallbackToH264(exitCode, plan.Codec, logs);
        if (shouldFallback)
        {
            _h265UnsupportedSerials.Add(device!.Serial);
            AppLog.Info("H.265 could not start; retrying with H.264 without changing resolution or bitrate.");
            _isStarting = true;
            UpdateDevicePresentation();
            try
            {
                var fallbackPlan = ScrcpyCommandBuilder.Build(device, _settings, CodecPreference.H264);
                StartMirrorCore(fallbackPlan, device, isFallback: true, autoStarted: false);
                return;
            }
            catch (Exception ex)
            {
                _isStarting = false;
                AppLog.Error("H.264 fallback failed to launch", ex);
                UpdateDevicePresentation();
                RestoreMainWindowFromMirror();
                ShowErrorOverlay(
                    "H.264 也未能启动",
                    "H.265 编码器不可用，自动回退 H.264 后仍无法开始投屏。请降低分辨率、帧率或码率后重试。",
                    MirrorErrorInterpreter.BuildDiagnostic(logs, exitCode) + "\n\nH.264 启动失败：\n" + ex.Message);
                return;
            }
        }

        RestoreMainWindowFromMirror();
        UpdateDevicePresentation();
        if (wasManual || exitCode == 0)
        {
            ShowToast("投屏已结束");
            return;
        }

        var explanation = MirrorErrorInterpreter.Explain(exitCode, logs);
        ShowErrorOverlay(
            exitCode == 2 ? "手机连接已断开" : "投屏未能继续",
            explanation,
            MirrorErrorInterpreter.BuildDiagnostic(logs, exitCode));
    }

    private async Task MaybeMinimizeForMirrorAsync(int sessionId)
    {
        if (_preview is not null || !_settings.MinimizeOnMirror)
        {
            return;
        }

        await Task.Delay(750);
        if (_closing || sessionId != _sessionId || _mirrorProcess is null)
        {
            return;
        }

        if (WindowState == WindowState.Normal)
        {
            WindowState = WindowState.Minimized;
        }
    }

    private void RestoreMainWindowFromMirror()
    {
        if (_preview is not null || _closing)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            Show();
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void ApplyMirroringPresentation()
    {
        var plan = _activePlan;
        var device = _activeDevice;
        if (plan is null || device is null)
        {
            return;
        }

        MirroringDeviceMeta.Text = $"{device.DisplayName} · USB 直连 · 手机画面正在实时传输";
        MirroringQuality.Text = plan.Summary;
        MirroringAudio.Text = plan.AudioForwarded
            ? "声音已同步"
            : (_settings.AudioEnabled ? "此系统不支持声音转发" : "静音模式");
        FallbackBadge.Visibility = _activeIsFallback ? Visibility.Visible : Visibility.Collapsed;
        MirrorTimer.Text = FormatElapsed(DateTimeOffset.Now - _sessionStartedAt);
    }

    private async Task StopMirroringAsync()
    {
        var process = _mirrorProcess;
        if (_preview is not null || process is null || _isStopping)
        {
            return;
        }

        _manualStopSessionId = _sessionId;
        _isStopping = true;
        UpdateSectionAvailability();
        try
        {
            process.CloseMainWindow();
        }
        catch (InvalidOperationException)
        {
            // The process may already have exited; the monitor below handles the outcome.
        }

        await Task.Delay(900);
        if (_closing || !ReferenceEquals(process, _mirrorProcess))
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            AppLog.Error("Failed to stop scrcpy process", ex);
        }
    }

    private async Task ScreenshotAsync()
    {
        if (_preview is not null || _activeDevice is null || _adb is null || _mirrorProcess is null)
        {
            return;
        }

        try
        {
            var safeName = SanitizeFileName(_activeDevice.DisplayName);
            var fileName = $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            var filePath = await _adb.CaptureScreenshotAsync(
                _activeDevice,
                Path.Combine(AppPaths.ScreenshotDirectory, fileName),
                _lifetimeCts.Token);
            AppLog.Info($"Screenshot saved: {filePath}");
            ShowToast($"截图已保存：图片\\清屏投屏\\{Path.GetFileName(filePath)}");
        }
        catch (OperationCanceledException)
        {
            // Closing the window cancels an in-flight screenshot.
        }
        catch (Exception ex)
        {
            AppLog.Error("Screenshot failed", ex);
            ShowErrorOverlay(
                "截图没有保存成功",
                "无法抓取手机画面。请确认手机仍保持连接后重试。",
                ex.Message);
        }
        finally
        {
            UpdateSectionAvailability();
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        if (cleaned.Length == 0)
        {
            cleaned = "Android";
        }

        return cleaned.Length > 40 ? cleaned[..40] : cleaned;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is { IsReady: true } device)
        {
            await StartMirrorAsync(device);
        }
        else
        {
            ShowToast("请先连接并授权一台 Android 手机");
        }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        await StopMirroringAsync();
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        await ScreenshotAsync();
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        if (!_engineReady)
        {
            await InitializeApplicationAsync();
            return;
        }

        if (_isInitializingEngine || _isStarting || IsMirroringNow)
        {
            return;
        }

        _showScanningOnNextScan = true;
        await ScanDevicesAsync();
    }

    private void DevicePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingDevicePicker || _loadingUi || _closing)
        {
            return;
        }

        if (DevicePicker.SelectedItem is not DeviceChoice choice)
        {
            return;
        }

        var device = _readyDevices.FirstOrDefault(item => item.Serial == choice.Serial);
        if (device is null)
        {
            return;
        }

        _selectedDevice = device;
        _settings.LastDeviceSerial = device.Serial;
        MarkSettingsDirty();
        UpdateDevicePresentation();
    }

    private void UpdateDevicePresentation()
    {
        var active = IsMirroringNow;
        DeviceCard.BorderBrush = active ? ActiveCardBorder : Brushes.Transparent;
        DeviceCard.Background = active ? ActiveCardBackground : Brushes.White;
        if (active)
        {
            DeviceCardSubtitle.Text = "实时画面已开启";
            ShowOnlyPanel(MirroringPanel);
            SetTopStatus("正在投屏", TopBlue);
            UpdateSectionAvailability();
            return;
        }

        var device = _selectedDevice;
        if (device is null)
        {
            DeviceCardSubtitle.Text = "USB 数据线";
            ShowOnlyPanel(EmptyPanel);
            SetTopStatus("等待手机连接", TopNeutral);
            UpdateSectionAvailability();
            return;
        }

        if (device.IsReady)
        {
            DeviceCardSubtitle.Text = _isStarting ? "正在连接手机…" : "设备已就绪";
            ShowOnlyPanel(ReadyPanel);
            ReadyDeviceName.Text = device.DisplayName;
            ReadyDeviceMeta.Text = device.MetaSummary;
            UpdateReadyDeviceChoices();
            SetTopStatus(_isStarting ? "正在开始投屏" : "手机已就绪", _isStarting ? TopBlue : TopGreen);
        }
        else
        {
            DeviceCardSubtitle.Text = "需要处理";
            ShowOnlyPanel(ActionRequiredPanel);
            ActionDeviceName.Text = device.DisplayName;
            switch (device.State)
            {
                case AdbDeviceState.Unauthorized:
                    ActionBadge.Text = "等待授权";
                    ActionTitle.Text = "发现新手机，还差最后一步";
                    ActionDescription.Text =
                        "请解锁手机，在“允许 USB 调试吗？”弹窗中勾选“始终允许使用这台计算机进行调试”，然后点击“允许”。完成后点击右侧按钮。";
                    ActionRescanLabel.Text = "已授权，重新检测";
                    SetTopStatus("手机等待授权", TopAmber);
                    break;
                case AdbDeviceState.Offline:
                    ActionBadge.Text = "设备离线";
                    ActionTitle.Text = "手机连接已离线";
                    ActionDescription.Text = "请重新插拔数据线，或换一个 USB 接口。等手机重新出现在设备列表后再开始投屏。";
                    ActionRescanLabel.Text = "重新检测设备";
                    SetTopStatus("手机连接离线", TopRed);
                    break;
                case AdbDeviceState.NoPermissions:
                    ActionBadge.Text = "权限不足";
                    ActionTitle.Text = "电脑暂时没有访问这台手机的 USB 权限";
                    ActionDescription.Text = "请换一个 USB 接口或数据线，并确认手机已解锁。如果使用公司电脑，USB 调试可能被系统策略禁用。";
                    ActionRescanLabel.Text = "重新检测设备";
                    SetTopStatus("USB 权限不足", TopAmber);
                    break;
                default:
                    ActionBadge.Text = device.StateText;
                    ActionTitle.Text = "手机当前不在正常的投屏模式";
                    ActionDescription.Text = "请将手机正常开机并开启 USB 调试，等待连接状态变为“已授权”。如果刚重启手机，请解锁后重新插拔数据线。";
                    ActionRescanLabel.Text = "重新检测设备";
                    SetTopStatus(device.StateText, TopAmber);
                    break;
            }
        }

        UpdateSectionAvailability();
    }

    private void UpdateReadyDeviceChoices()
    {
        var signature = string.Join("\n", _readyDevices.Select(device => $"{device.Serial}\t{device.Label}"));
        if (!string.Equals(signature, _deviceChoicesSignature, StringComparison.Ordinal))
        {
            _deviceChoices.Clear();
            _deviceChoices.AddRange(_readyDevices.Select(device => new DeviceChoice(device.Serial, device.Label)));
            _deviceChoicesSignature = signature;
            _syncingDevicePicker = true;
            try
            {
                DevicePicker.ItemsSource = null;
                DevicePicker.ItemsSource = _deviceChoices;
            }
            finally
            {
                _syncingDevicePicker = false;
            }
        }

        _syncingDevicePicker = true;
        try
        {
            DevicePicker.SelectedItem = _deviceChoices.FirstOrDefault(choice => choice.Serial == _selectedDevice?.Serial);
        }
        finally
        {
            _syncingDevicePicker = false;
        }

        var multiple = _readyDevices.Count > 1;
        DevicePicker.Visibility = multiple ? Visibility.Visible : Visibility.Collapsed;
        ReadyDeviceName.Visibility = multiple ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateSectionAvailability()
    {
        var editable = _engineReady && !IsMirroringNow && !_isStarting;
        QualityCard.IsEnabled = editable;
        OptionsCard.IsEnabled = editable;
        var canRescan = !_isInitializingEngine && !_isStarting && !IsMirroringNow;
        RescanButton.IsEnabled = canRescan;
        ActionRescanButton.IsEnabled = canRescan;
        DevicePicker.IsEnabled = !_isStarting && !IsMirroringNow;
        StartButton.IsEnabled = _engineReady && !_isStarting && !IsMirroringNow && _selectedDevice is { IsReady: true };
        StartButtonText.Text = _isStarting ? "正在连接手机…" : "开始高清投屏";
        ScreenshotButton.IsEnabled = IsMirroringNow && !_isStopping;
        StopButton.IsEnabled = IsMirroringNow && !_isStopping;
        StopButtonText.Text = _isStopping ? "正在结束…" : "结束投屏";
    }

    private void ShowOnlyPanel(FrameworkElement visiblePanel)
    {
        ScanningPanel.Visibility = ReferenceEquals(visiblePanel, ScanningPanel) ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = ReferenceEquals(visiblePanel, EmptyPanel) ? Visibility.Visible : Visibility.Collapsed;
        ActionRequiredPanel.Visibility = ReferenceEquals(visiblePanel, ActionRequiredPanel) ? Visibility.Visible : Visibility.Collapsed;
        ReadyPanel.Visibility = ReferenceEquals(visiblePanel, ReadyPanel) ? Visibility.Visible : Visibility.Collapsed;
        MirroringPanel.Visibility = ReferenceEquals(visiblePanel, MirroringPanel) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetTopStatus(string text, Brush color)
    {
        TopStatusText.Text = text;
        TopStatusText.Foreground = color;
        TopStatusDot.Fill = color;
    }

    private void SetEngineStatus(string tone, string text)
    {
        EngineStatusText.Text = text;
        EngineStatusDot.Fill = tone switch
        {
            "ready" => EngineReadyBrush,
            "error" => EngineErrorBrush,
            _ => EngineBusyBrush,
        };
    }

    private void ApplySettingsToControls()
    {
        var previous = _loadingUi;
        _loadingUi = true;
        try
        {
            BitrateSlider.Value = _settings.BitrateMbps;
            SelectComboByTag(CodecCombo, _settings.VideoCodec.ToString());
            SelectComboByTag(FpsCombo, _settings.MaxFps.ToString(CultureInfo.InvariantCulture));
            AudioSwitch.IsChecked = _settings.AudioEnabled;
            ScreenOffSwitch.IsChecked = _settings.TurnScreenOff;
            TopmostSwitch.IsChecked = _settings.AlwaysOnTop;
            AutoMirrorSwitch.IsChecked = _settings.AutoMirror;
            MinimizeSwitch.IsChecked = _settings.MinimizeOnMirror;
            ApplyPresetSelectionFromSettings();
            RefreshQualityIndicators();
        }
        finally
        {
            _loadingUi = previous;
        }
    }

    private static void SelectComboByTag(ComboBox comboBox, string tag)
    {
        foreach (var item in comboBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.Ordinal))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }

    private void ApplyPresetSelectionFromSettings()
    {
        var match = QualityPreset.Match(_settings);
        PresetHd.IsChecked = match?.Id == "hd";
        PresetNative.IsChecked = match?.Id == "native";
        PresetBalanced.IsChecked = match?.Id == "balanced";
    }

    private void RefreshQualityIndicators()
    {
        BitrateValue.Text = $"{_settings.BitrateMbps} Mbps";
        QualityStateBadge.Text = QualityPreset.Match(_settings)?.Badge ?? "自定义";
        SidebarQuality.Text = $"{_settings.ResolutionName} · {_settings.MaxFps} FPS";
        SidebarQualityDetail.Text = $"{_settings.BitrateMbps} Mbps · {_settings.CodecPreferenceName}";
        ReadyQualityHint.Text = $"准备以 {_settings.ResolutionName} · {_settings.BitrateMbps} Mbps · {_settings.MaxFps} FPS 投屏";
    }

    private void CommitQualityChange()
    {
        var previous = _loadingUi;
        _loadingUi = true;
        try
        {
            ApplyPresetSelectionFromSettings();
            RefreshQualityIndicators();
        }
        finally
        {
            _loadingUi = previous;
        }

        MarkSettingsDirty();
    }

    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || IsMirroringNow || _isStarting || sender is not RadioButton radioButton)
        {
            return;
        }

        var preset = QualityPreset.Find(radioButton.Tag?.ToString());
        if (preset is null)
        {
            return;
        }

        _settings.MaxSize = preset.MaxSize;
        _settings.MaxFps = preset.MaxFps;
        _settings.BitrateMbps = preset.BitrateMbps;
        _settings.VideoCodec = preset.VideoCodec;
        var previous = _loadingUi;
        _loadingUi = true;
        try
        {
            BitrateSlider.Value = _settings.BitrateMbps;
            SelectComboByTag(CodecCombo, _settings.VideoCodec.ToString());
            SelectComboByTag(FpsCombo, _settings.MaxFps.ToString(CultureInfo.InvariantCulture));
            RefreshQualityIndicators();
        }
        finally
        {
            _loadingUi = previous;
        }

        MarkSettingsDirty();
    }

    private void Bitrate_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi)
        {
            return;
        }

        _settings.BitrateMbps = (int)Math.Round(e.NewValue);
        CommitQualityChange();
    }

    private void CodecCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi)
        {
            return;
        }

        if (CodecCombo.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<CodecPreference>(tag, ignoreCase: true, out var codec))
        {
            _settings.VideoCodec = codec;
            CommitQualityChange();
        }
    }

    private void FpsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi)
        {
            return;
        }

        if (FpsCombo.SelectedItem is ComboBoxItem { Tag: string tag }
            && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fps))
        {
            _settings.MaxFps = fps;
            CommitQualityChange();
        }
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || sender is not CheckBox checkBox)
        {
            return;
        }

        var enabled = checkBox.IsChecked == true;
        switch (checkBox.Tag as string)
        {
            case "audio":
                _settings.AudioEnabled = enabled;
                break;
            case "screen-off":
                _settings.TurnScreenOff = enabled;
                break;
            case "on-top":
                _settings.AlwaysOnTop = enabled;
                break;
            case "auto-mirror":
                _settings.AutoMirror = enabled;
                break;
            case "minimize":
                _settings.MinimizeOnMirror = enabled;
                break;
            default:
                return;
        }

        MarkSettingsDirty();
    }

    private void MarkSettingsDirty()
    {
        if (_preview is not null)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void PersistSettings()
    {
        if (_preview is not null)
        {
            return;
        }

        try
        {
            SettingsStore.Save(AppPaths.SettingsFile, _settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Saving settings failed", ex);
        }
    }

    private void SessionTimer_Tick(object? sender, EventArgs e)
    {
        if (_previewMirroring)
        {
            return;
        }

        if (_mirrorProcess is not null)
        {
            MirrorTimer.Text = FormatElapsed(DateTimeOffset.Now - _sessionStartedAt);
        }
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        return elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private void ShowHelp()
    {
        HelpOverlay.Visibility = Visibility.Visible;
    }

    private void CloseHelp()
    {
        HelpOverlay.Visibility = Visibility.Collapsed;
    }

    private void OpenHelp_Click(object sender, RoutedEventArgs e) => ShowHelp();

    private void CloseHelp_Click(object sender, RoutedEventArgs e) => CloseHelp();

    private void HelpBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseHelp();

    private void BlockPointer(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void ShowErrorOverlay(string title, string message, string detail)
    {
        ErrorTitle.Text = title;
        ErrorMessage.Text = message;
        ErrorDetailText.Text = string.IsNullOrWhiteSpace(detail) ? "没有可用的诊断信息。" : detail.Trim();
        _lastDiagnostic = $"{title}\n{message}\n\n{detail}".Trim();
        ErrorOverlay.Visibility = Visibility.Visible;
    }

    private void CloseErrorOverlay()
    {
        ErrorOverlay.Visibility = Visibility.Collapsed;
    }

    private void CloseError_Click(object sender, RoutedEventArgs e) => CloseErrorOverlay();

    private void ErrorBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseErrorOverlay();

    private void CopyDiagnostic_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_lastDiagnostic);
            ShowToast("诊断信息已复制到剪贴板");
        }
        catch (Exception ex)
        {
            AppLog.Error("Copying diagnostics failed", ex);
            ShowToast("复制失败，请重试");
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDirectory);
            var startInfo = new ProcessStartInfo { FileName = "explorer.exe", UseShellExecute = true };
            startInfo.ArgumentList.Add(AppPaths.LogDirectory);
            Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Opening log directory failed", ex);
            ShowToast("无法打开日志文件夹");
        }
    }

    private void ShowToast(string message)
    {
        if (_preview is not null)
        {
            return;
        }

        ToastText.Text = message;
        ToastHost.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void TitleArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }

        if (e.ButtonState != MouseButtonState.Pressed || WindowState == WindowState.Maximized)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // A drag can end between the button state check and DragMove.
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        MaximizeGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (ErrorOverlay.Visibility == Visibility.Visible)
            {
                CloseErrorOverlay();
                e.Handled = true;
            }
            else if (HelpOverlay.Visibility == Visibility.Visible)
            {
                CloseHelp();
                e.Handled = true;
            }
        }
        else if (e.Key == Key.F1 && ErrorOverlay.Visibility != Visibility.Visible)
        {
            ShowHelp();
            e.Handled = true;
        }
    }

    public void ActivateFromSecondInstance()
    {
        if (_closing)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            Show();
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_preview is not null || _allowClose)
        {
            _closing = true;
            return;
        }

        if (!IsMirroringNow)
        {
            _closing = true;
            return;
        }

        e.Cancel = true;
        var result = MessageBox.Show(
            this,
            "正在投屏。退出清屏投屏会结束本次投屏，确定要退出吗？",
            "退出清屏投屏",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        _allowClose = true;
        _closing = true;
        TerminateMirrorImmediately();
        Close();
    }

    private void TerminateMirrorImmediately()
    {
        var process = _mirrorProcess;
        _mirrorProcess = null;
        _activePlan = null;
        _activeDevice = null;
        _sessionTimer.Stop();
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            AppLog.Error("Failed to terminate mirror process on exit", ex);
        }
        finally
        {
            process.Dispose();
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _closing = true;
        _deviceTimer.Stop();
        _sessionTimer.Stop();
        _saveTimer.Stop();
        _toastTimer.Stop();
        _lifetimeCts.Cancel();
        TerminateMirrorImmediately();

        if (_preview is null)
        {
            PersistSettings();
            AppLog.Info("Application stopped.");
        }

        _lifetimeCts.Dispose();
    }

    private async Task RunPreviewAsync(PreviewOptions preview)
    {
        _engineReady = true;
        SetEngineStatus("ready", "投屏引擎已就绪");
        var demoDevice = new DeviceInfo(
            "QP-PREVIEW",
            AdbDeviceState.Device,
            "device",
            "Xiaomi 14",
            "14",
            34,
            1080,
            2400,
            86);

        switch (preview.State)
        {
            case "scanning":
                ScanningHintText.Text = "正在寻找已连接的手机…";
                ShowOnlyPanel(ScanningPanel);
                DeviceCardSubtitle.Text = "正在检测";
                SetTopStatus("正在检测手机", TopBlue);
                break;
            case "empty":
                _devices.Clear();
                _readyDevices.Clear();
                _selectedDevice = null;
                UpdateDevicePresentation();
                break;
            case "auth":
                var unauthorized = demoDevice with
                {
                    State = AdbDeviceState.Unauthorized,
                    RawState = "unauthorized",
                    AndroidVersion = null,
                    Sdk = null,
                    ScreenWidth = null,
                    ScreenHeight = null,
                    BatteryPercent = null,
                };
                _devices.Add(unauthorized);
                _selectedDevice = unauthorized;
                UpdateDevicePresentation();
                break;
            case "mirroring":
                PopulatePreviewDevice(demoDevice);
                _previewMirroring = true;
                _activeDevice = demoDevice;
                _activePlan = ScrcpyCommandBuilder.Build(demoDevice, _settings, CodecPreference.H265);
                _activeIsFallback = false;
                _sessionStartedAt = DateTimeOffset.Now.AddSeconds(-108);
                ApplyMirroringPresentation();
                UpdateDevicePresentation();
                MirrorTimer.Text = "01:48";
                break;
            case "multi":
                PopulatePreviewDevice(demoDevice);
                var secondDevice = new DeviceInfo(
                    "QP-PREVIEW-2",
                    AdbDeviceState.Device,
                    "device",
                    "Pixel 8 Pro",
                    "15",
                    35,
                    1344,
                    2992,
                    72);
                _devices.Add(secondDevice);
                _readyDevices.Add(secondDevice);
                UpdateDevicePresentation();
                break;
            case "help":
                PopulatePreviewDevice(demoDevice);
                UpdateDevicePresentation();
                HelpOverlay.Visibility = Visibility.Visible;
                break;
            case "error":
                PopulatePreviewDevice(demoDevice);
                UpdateDevicePresentation();
                ShowErrorOverlay(
                    "投屏未能开始",
                    "视频编码器无法按当前设置启动。请降低分辨率、帧率或码率后重试；如果当前不是 H.264，也可以切换为 H.264。",
                    "exit_code=1\nERROR: Could not create video encoder for h265\n[server] ERROR: Failed to initialize video encoder");
                break;
            default:
                PopulatePreviewDevice(demoDevice);
                UpdateDevicePresentation();
                break;
        }

        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(350);
        RenderPreviewToFile(preview.OutputPath, preview.DpiScale);
        _allowClose = true;
        _closing = true;
        Close();
        Application.Current.Shutdown(0);
    }

    private void PopulatePreviewDevice(DeviceInfo device)
    {
        _devices.Clear();
        _devices.Add(device);
        _readyDevices.Clear();
        _readyDevices.Add(device);
        _selectedDevice = device;
    }

    private void RenderPreviewToFile(string outputPath, double scale)
    {
        RootGrid.UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(RootGrid.ActualWidth * scale));
        var height = Math.Max(1, (int)Math.Ceiling(RootGrid.ActualHeight * scale));
        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(RootGrid);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var stream = File.Create(outputPath);
        encoder.Save(stream);
    }
}
