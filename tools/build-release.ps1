[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$SkipSmokeTest
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$version = '1.0.0'
$configuration = 'Release'

$localDotnet = Join-Path $root '.dotnet\dotnet.exe'
if (Test-Path -LiteralPath $localDotnet) {
    $dotnet = $localDotnet
}
else {
    $dotnetCommand = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if (-not $dotnetCommand) {
        throw 'No .NET SDK was found. Run tools\fetch-sdk.ps1 or install the .NET 10 SDK.'
    }

    $dotnet = $dotnetCommand.Source
}

$sdks = @(& $dotnet --list-sdks)
if ($LASTEXITCODE -ne 0 -or -not ($sdks | Where-Object { $_ -match '^10\.' })) {
    throw 'The .NET 10 SDK is required. Run tools\fetch-sdk.ps1 first.'
}

$embeddedArchive = Join-Path $root 'src\CrispMirror\Assets\scrcpy-win64-v5.1.zip'
if (-not (Test-Path -LiteralPath $embeddedArchive)) {
    throw 'The embedded scrcpy archive is missing. Run tools\fetch-backend.ps1 and python tools\make_assets.py.'
}

if (-not $SkipTests) {
    & $dotnet test (Join-Path $root 'tests\CrispMirror.Tests\CrispMirror.Tests.csproj') -c $configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed with exit code $LASTEXITCODE."
    }
}

$buildRoot = Join-Path $root '.build'
$publishDir = Join-Path $buildRoot 'publish'
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
& $dotnet publish (Join-Path $root 'src\CrispMirror\CrispMirror.csproj') `
    -c $configuration `
    -r win-x64 `
    --self-contained true `
    --nologo `
    -o $publishDir `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:PublishTrimmed=false `
    -p:DebugType=None `
    -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$publishedExe = Join-Path $publishDir 'CrispMirror.exe'
if (-not (Test-Path -LiteralPath $publishedExe)) {
    throw "Published executable was not found at $publishedExe."
}

$dist = Join-Path $root 'dist'
if (Test-Path -LiteralPath $dist) {
    $resolvedDist = (Resolve-Path -LiteralPath $dist).Path
    if (-not $resolvedDist.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Refusing to clear a dist directory outside the project root.'
    }

    Remove-Item -LiteralPath $resolvedDist -Recurse -Force
}

# Keep this Windows PowerShell 5.1-compatible script ASCII-only so it runs
# correctly without relying on the caller's script encoding.
$appName = 'CrispMirror'
$manualName = (-join ([char[]](0x4F7F, 0x7528, 0x8BF4, 0x660E))) + '.txt'
$releaseName = "$appName-v$version-win-x64"
$releaseDir = Join-Path $dist $releaseName
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

$releaseExe = Join-Path $releaseDir "$appName.exe"
Copy-Item -LiteralPath $publishedExe -Destination $releaseExe
Copy-Item -LiteralPath (Join-Path $root "packaging\$manualName") -Destination $releaseDir
Copy-Item -LiteralPath (Join-Path $root 'packaging\THIRD_PARTY_NOTICES.txt') -Destination $releaseDir
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $releaseDir 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $root 'THIRD_PARTY\licenses') -Destination $releaseDir -Recurse

if (-not $SkipSmokeTest) {
    $smokeImage = Join-Path $buildRoot 'smoke-ready.png'
    $smoke = Start-Process -FilePath $releaseExe `
        -ArgumentList @('--preview', ('"{0}"' -f $smokeImage), '--state', 'ready') `
        -PassThru -Wait
    if ($smoke.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $smokeImage)) {
        throw "The published executable failed its self-contained preview smoke test (exit $($smoke.ExitCode))."
    }

    Write-Host 'Single-file smoke test passed.'
}

$zipPath = Join-Path $dist "$releaseName.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory(
    $releaseDir,
    $zipPath,
    [IO.Compression.CompressionLevel]::Optimal,
    $true)

$distExe = Join-Path $dist "$appName.exe"
Copy-Item -LiteralPath $releaseExe -Destination $distExe -Force
Copy-Item -LiteralPath (Join-Path $root "packaging\$manualName") -Destination $dist -Force
Copy-Item -LiteralPath (Join-Path $root 'packaging\THIRD_PARTY_NOTICES.txt') -Destination $dist -Force
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $dist 'LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $root 'THIRD_PARTY\licenses') -Destination $dist -Recurse -Force

$exeHash = (Get-FileHash -LiteralPath $distExe -Algorithm SHA256).Hash.ToLowerInvariant()
$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$checksums = @(
    "$exeHash  $appName.exe"
    "$zipHash  $releaseName.zip"
) -join "`n"
[IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS.txt'), $checksums + "`n", [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host "Release folder: $releaseDir"
Write-Host "Release zip:    $zipPath"
Write-Host "Executable:     $distExe"
Write-Host "SHA-256 (exe):  $exeHash"
Write-Host "SHA-256 (zip):  $zipHash"
