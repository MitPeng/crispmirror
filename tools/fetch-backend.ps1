[CmdletBinding()]
param(
    [string]$DownloadRoot
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if ([string]::IsNullOrWhiteSpace($DownloadRoot)) {
    $DownloadRoot = Join-Path $PSScriptRoot '..\_download'
}
$downloadRoot = [IO.Path]::GetFullPath($DownloadRoot)
$zipPath = Join-Path $downloadRoot 'scrcpy-win64-v5.1.zip'
$extractPath = Join-Path $downloadRoot 'scrcpy'
$url = 'https://github.com/Genymobile/scrcpy/releases/download/v5.1/scrcpy-win64-v5.1.zip'
$expectedSha256 = 'c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4'

New-Item -ItemType Directory -Path $downloadRoot -Force | Out-Null

function Test-ZipHash {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return $false
    }

    return ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() -eq $expectedSha256)
}

if (-not (Test-ZipHash -Path $zipPath)) {
    if (Test-Path -LiteralPath $zipPath) {
        Write-Host 'Existing archive has an unexpected hash; downloading again.'
        Remove-Item -LiteralPath $zipPath -Force
    }

    $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
    if (-not $curl) {
        throw 'curl.exe is required to download the official scrcpy release archive.'
    }

    & $curl.Source -L --fail --retry 5 --retry-delay 2 --connect-timeout 20 -C - -o $zipPath $url
    if ($LASTEXITCODE -ne 0) {
        throw "Downloading scrcpy failed with curl exit code $LASTEXITCODE."
    }
}

if (-not (Test-ZipHash -Path $zipPath)) {
    throw "scrcpy archive SHA-256 does not match the expected official release digest: $expectedSha256"
}

$markerPath = Join-Path $extractPath '.archive-sha256'
$extractedScrcpy = Join-Path $extractPath 'scrcpy-win64-v5.1\scrcpy.exe'
$alreadyExtracted = (Test-Path -LiteralPath $extractedScrcpy) -and (Test-Path -LiteralPath $markerPath) -and ((Get-Content -LiteralPath $markerPath -Raw).Trim() -eq $expectedSha256)

if (-not $alreadyExtracted) {
    if (Test-Path -LiteralPath $extractPath) {
        $resolvedExtract = (Resolve-Path -LiteralPath $extractPath).Path
        if (-not $resolvedExtract.StartsWith($downloadRoot, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Refusing to clear an extraction folder outside the download root.'
        }

        Remove-Item -LiteralPath $resolvedExtract -Recurse -Force
    }

    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractPath -Force
    [IO.File]::WriteAllText($markerPath, $expectedSha256 + "`n", [Text.UTF8Encoding]::new($false))
}
else {
    Write-Host 'Verified scrcpy 5.1 extraction is already present.'
}

Write-Host "Verified scrcpy 5.1 archive (SHA-256 $expectedSha256)."
Write-Host "Extracted to $extractPath"
Write-Host 'Run "python tools/make_assets.py" next to rebuild the icon and embedded archive.'
