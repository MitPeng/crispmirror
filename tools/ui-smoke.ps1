param(
    [string]$Exe
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($Exe)) {
    $candidate = Get-ChildItem -LiteralPath (Join-Path $root 'dist') -Filter '*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $candidate) {
        throw 'No published exe found in dist. Run tools\build-release.ps1 first, or pass -Exe.'
    }
    $Exe = $candidate.FullName
}
$Exe = (Resolve-Path -LiteralPath $Exe).Path

$alreadyRunning = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe }
if ($alreadyRunning) {
    throw 'The app is already running. Close it before running the UI smoke test.'
}

$dataDir = Join-Path $env:LOCALAPPDATA 'CrispMirror'
$settingsPath = Join-Path $dataDir 'settings.json'
$backupPath = Join-Path $env:TEMP 'CrispMirror-uia-settings-backup.json'
$hadSettings = Test-Path -LiteralPath $settingsPath
if ($hadSettings) {
    Copy-Item -LiteralPath $settingsPath -Destination $backupPath -Force
}

# Seed known values with auto-mirror disabled so a connected phone cannot start
# a mirror session and disable the quality controls during the test.
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
$seedSettings = [ordered]@{
    MaxSize = 1920
    MaxFps = 60
    BitrateMbps = 16
    VideoCodec = 'Auto'
    AudioEnabled = $true
    TurnScreenOff = $true
    StayAwake = $true
    AlwaysOnTop = $false
    AutoMirror = $false
    MinimizeOnMirror = $true
    LastDeviceSerial = $null
}
[IO.File]::WriteAllText($settingsPath, ($seedSettings | ConvertTo-Json), [Text.UTF8Encoding]::new($false))

function Find-ByAutomationId {
    param($Root, [string]$Id)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $element = $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if ($null -eq $element) {
        throw "Automation element not found: $Id"
    }
    return $element
}

function Get-SavedSettings {
    # Settings writes are debounced by 450 ms; wait for that timer before reading.
    Start-Sleep -Milliseconds 900
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        Start-Sleep -Milliseconds 200
        if (Test-Path -LiteralPath $settingsPath) {
            try {
                return (Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json)
            }
            catch {
                # The writer may be between its atomic temp-write and move steps.
            }
        }
    }
    throw 'Settings file was not readable.'
}

function Assert-Value {
    param($Actual, $Expected, [string]$Label)
    if ($Actual -ne $Expected) {
        throw "Assertion failed: $Label expected '$Expected' but was '$Actual'."
    }
    Write-Host "PASS $Label = $Actual"
}

$process = $null
try {
    $process = Start-Process -FilePath $Exe -PassThru
    $deadline = (Get-Date).AddSeconds(20)
    do {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
    } while ($process.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline)
    if ($process.MainWindowHandle -eq 0) {
        throw 'Main window did not appear.'
    }

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $deadline = (Get-Date).AddSeconds(20)
    $native = $null
    while ($null -eq $native -and (Get-Date) -lt $deadline) {
        try {
            $native = Find-ByAutomationId -Root $root -Id 'PresetNative'
        }
        catch {
            Start-Sleep -Milliseconds 250
        }
    }
    if ($null -eq $native) {
        throw 'Quality controls did not appear in the automation tree.'
    }

    # Wait for backend initialization to enable the quality controls.
    $deadline = (Get-Date).AddSeconds(20)
    while (-not $native.Current.IsEnabled -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $native = Find-ByAutomationId -Root $root -Id 'PresetNative'
    }
    if (-not $native.Current.IsEnabled) {
        throw 'Quality controls never became enabled.'
    }

    Write-Host "Preset name: $($native.Current.Name)"
    $selection = $native.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
    $settings = Get-SavedSettings
    Assert-Value $settings.MaxSize 0 'native MaxSize'
    Assert-Value $settings.BitrateMbps 24 'native bitrate'
    Assert-Value $settings.MaxFps 60 'native fps'
    Assert-Value $settings.VideoCodec 'Auto' 'native codec'

    $slider = Find-ByAutomationId -Root $root -Id 'BitrateSlider'
    $range = $slider.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
    $range.SetValue(18)
    $settings = Get-SavedSettings
    Assert-Value $settings.BitrateMbps 18 'manual bitrate'
    Assert-Value $settings.MaxSize 0 'manual keeps resolution'

    $topmost = Find-ByAutomationId -Root $root -Id 'TopmostSwitch'
    $toggle = $topmost.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $toggle.Toggle()
    $settings = Get-SavedSettings
    Assert-Value $settings.AlwaysOnTop $true 'topmost on'
    Assert-Value $settings.BitrateMbps 18 'setting persists'
    $toggle.Toggle()
    $settings = Get-SavedSettings
    Assert-Value $settings.AlwaysOnTop $false 'topmost off'

    $hd = Find-ByAutomationId -Root $root -Id 'PresetHd'
    $hdPattern = $hd.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $hdPattern.Select()
    $settings = Get-SavedSettings
    Assert-Value $settings.MaxSize 1920 'hd MaxSize'
    Assert-Value $settings.BitrateMbps 16 'hd bitrate'
    Assert-Value $settings.MaxFps 60 'hd fps'
    Assert-Value $settings.VideoCodec 'Auto' 'hd codec'

    $fpsCombo = Find-ByAutomationId -Root $root -Id 'FpsCombo'
    $expandFps = $fpsCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expandFps.Expand()
    Start-Sleep -Milliseconds 400
    $listCondition = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)),
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem)))
    $fpsItems = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $listCondition)
    $fpsNames = @()
    foreach ($item in $fpsItems) { $fpsNames += $item.Current.Name }
    Write-Host "FPS popup items: $($fpsItems.Count) ($($fpsNames -join ' | '))"
    if ($fpsItems.Count -lt 4) {
        throw 'FPS combo did not expose four selectable items.'
    }
    $fpsTargetName = ('120 ' + [char]0x5E27)
    $fpsTarget = $null
    foreach ($item in $fpsItems) {
        if ($item.Current.Name -ne $fpsTargetName) { continue }
        $supported = @($item.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName })
        if ($supported -contains 'SelectionItemPatternIdentifiers.Pattern') {
            $fpsTarget = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            break
        }
    }
    if ($null -eq $fpsTarget) {
        throw 'Selectable 120 FPS item was not found in the open dropdown.'
    }
    $fpsTarget.Select()
    $settings = Get-SavedSettings
    Assert-Value $settings.MaxFps 120 'combo fps'
    Assert-Value $settings.BitrateMbps 16 'combo change keeps bitrate'
    $hdPattern = (Find-ByAutomationId -Root $root -Id 'PresetHd').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $hdPattern.Select()
    $settings = Get-SavedSettings
    Assert-Value $settings.MaxFps 60 'preset resets fps'

    $codecCombo = Find-ByAutomationId -Root $root -Id 'CodecCombo'
    $expandCodec = $codecCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expandCodec.Expand()
    Start-Sleep -Milliseconds 400
    $codecItems = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $listCondition)
    Write-Host "Codec popup items: $($codecItems.Count)"
    if ($codecItems.Count -lt 3) {
        throw 'Codec combo did not expose three selectable items.'
    }
    $codecTarget = $null
    foreach ($item in $codecItems) {
        if ($item.Current.Name -notmatch '^H\.264') { continue }
        $supported = @($item.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName })
        if ($supported -contains 'SelectionItemPatternIdentifiers.Pattern') {
            $codecTarget = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            break
        }
    }
    if ($null -eq $codecTarget) {
        throw 'Selectable H.264 item was not found in the open dropdown.'
    }
    $codecTarget.Select()
    $settings = Get-SavedSettings
    Assert-Value $settings.VideoCodec 'H264' 'combo codec'
    $hdPattern = (Find-ByAutomationId -Root $root -Id 'PresetHd').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $hdPattern.Select()
    $settings = Get-SavedSettings
    Assert-Value $settings.VideoCodec 'Auto' 'preset resets codec'

    Write-Host 'UI_AUTOMATION_SMOKE=OK'
}
finally {
    if ($null -ne $process) {
        $process.Refresh()
        if (-not $process.HasExited) {
            [void]$process.CloseMainWindow()
            if (-not $process.WaitForExit(4000)) {
                Stop-Process -Id $process.Id -Force
            }
        }
    }

    Start-Sleep -Milliseconds 300
    if ($hadSettings) {
        Copy-Item -LiteralPath $backupPath -Destination $settingsPath -Force
    }
    elseif (Test-Path -LiteralPath $settingsPath) {
        Remove-Item -LiteralPath $settingsPath -Force
    }
}
