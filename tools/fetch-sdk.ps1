[CmdletBinding()]
param(
    [string]$Channel = '10.0',
    [string]$InstallDir
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $InstallDir = Join-Path $root '.dotnet'
}
$toolsDir = Join-Path $root '.tools'
$installer = Join-Path $toolsDir 'dotnet-install.ps1'
New-Item -ItemType Directory -Path $toolsDir -Force | Out-Null

$resolvedInstall = [IO.Path]::GetFullPath($InstallDir)
$existingDotnet = Join-Path $resolvedInstall 'dotnet.exe'
if (Test-Path -LiteralPath $existingDotnet) {
    $existingSdks = @(& $existingDotnet --list-sdks)
    if ($existingSdks | Where-Object { $_ -match '^10\.' }) {
        Write-Host 'A .NET 10 SDK is already installed locally.'
        & $existingDotnet --list-sdks
        return
    }
}

if (-not (Test-Path -LiteralPath $installer)) {
    & curl.exe -L --fail --retry 3 --connect-timeout 20 --max-time 90 -o $installer 'https://dot.net/v1/dotnet-install.ps1'
    if ($LASTEXITCODE -ne 0) {
        throw 'Unable to download the official dotnet-install.ps1 script.'
    }
}

& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $installer -Channel $Channel -Quality GA -InstallDir $resolvedInstall -NoPath
if ($LASTEXITCODE -ne 0) {
    throw "Installing the .NET SDK failed with exit code $LASTEXITCODE."
}

$dotnet = Join-Path $resolvedInstall 'dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    throw "The SDK was not found at $dotnet after installation."
}

& $dotnet --list-sdks
Write-Host "Local SDK installed at $resolvedInstall"
