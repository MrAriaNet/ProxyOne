<#
.SYNOPSIS
    Builds, tests, and packages ProxyOne.

.DESCRIPTION
    Restores the solution, optionally runs the unit tests, publishes the Windows app in the
    requested flavors, and packages each flavor as a zip in the output folder together with a
    SHA256SUMS.txt file.

    Flavors:
      portable             Self-contained single ProxyOne.exe (no .NET required on the target).
      framework-dependent  Small single ProxyOne.exe that requires the .NET 8 Desktop Runtime.

.PARAMETER Version
    SemVer version embedded in the exe and used in zip names, e.g. 1.0.0 or 1.1.0-beta.1.

.PARAMETER Flavor
    Which build(s) to produce: all (default), portable, or framework-dependent.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER Runtime
    Target runtime identifier. Defaults to win-x64.

.PARAMETER OutputDir
    Folder for the zip files and checksums. Defaults to .\dist.

.PARAMETER SkipTests
    Skip running the unit tests.

.PARAMETER NoZip
    Leave the published files in <OutputDir>\<flavor>\ instead of zipping them.

.PARAMETER Clean
    Delete bin, obj, and the output folder before building.

.EXAMPLE
    .\build.ps1
    Builds both flavors as version 0.0.0-dev and runs tests.

.EXAMPLE
    .\build.ps1 -Version 1.2.0 -Flavor portable -Clean
#>
[CmdletBinding()]
param(
    [string]$Version = '0.0.0-dev',
    [ValidateSet('all', 'portable', 'framework-dependent')]
    [string]$Flavor = 'all',
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$OutputDir = '',
    [switch]$SkipTests,
    [switch]$NoZip,
    [switch]$Clean
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$solution = Join-Path $root 'ProxyOne.sln'
$appProject = Join-Path $root 'src\ProxyOne.App\ProxyOne.App.csproj'
if (-not $OutputDir) { $OutputDir = Join-Path $root 'dist' }
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
$stagingDir = Join-Path $root 'out'

function Write-Step([string]$message) {
    Write-Host ''
    Write-Host "==> $message" -ForegroundColor Cyan
}

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit code $LASTEXITCODE." }
}

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z\.-]+)?$') {
    throw "Version '$Version' is not valid SemVer (expected e.g. 1.2.3 or 1.2.3-beta.1)."
}
$fileVersion = ($Version -split '-')[0] + '.0'

function Test-DotnetSdk([string]$dotnetExe) {
    if (-not (Test-Path -LiteralPath $dotnetExe)) { return $false }
    $sdks = & $dotnetExe --list-sdks 2>$null
    return ($LASTEXITCODE -eq 0) -and ($sdks | Where-Object { $_ -match '^8\.' })
}

# A dotnet.exe that only has runtimes installed (e.g. the Desktop Runtime in Program Files) can
# shadow a user-level SDK on PATH, so pick the first host that actually has a .NET 8 SDK.
$candidates = @()
if ($env:DOTNET_ROOT) { $candidates += Join-Path $env:DOTNET_ROOT 'dotnet.exe' }
$candidates += Get-Command dotnet -All -CommandType Application -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }
$candidates += Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
$candidates += Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$candidates += Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'

$dotnetExe = $candidates | Select-Object -Unique | Where-Object { Test-DotnetSdk $_ } | Select-Object -First 1
if (-not $dotnetExe) {
    throw ".NET 8 SDK not found (a .NET Runtime alone cannot build). Install the .NET 8 SDK (x64) from https://dotnet.microsoft.com/download/dotnet/8.0"
}
$dotnetDir = Split-Path $dotnetExe -Parent
$env:PATH = "$dotnetDir;$env:PATH"
$env:DOTNET_ROOT = $dotnetDir

$env:DOTNET_NOLOGO = 'true'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = 'true'

Write-Host "ProxyOne build  version=$Version  flavor=$Flavor  config=$Configuration  runtime=$Runtime" -ForegroundColor Green
Write-Host "dotnet SDK $(& dotnet --version)  ($dotnetExe)"

if ($Clean) {
    Write-Step 'Cleaning'
    $dirs = @($OutputDir, $stagingDir)
    foreach ($project in 'src\ProxyOne.App', 'src\ProxyOne.Core', 'tests\ProxyOne.Core.Tests') {
        $dirs += Join-Path $root "$project\bin"
        $dirs += Join-Path $root "$project\obj"
    }
    foreach ($dir in $dirs) {
        if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    }
}

Write-Step 'Restoring'
Invoke-Dotnet restore $solution

if (-not $SkipTests) {
    Write-Step 'Running tests'
    $testResults = Join-Path $root 'TestResults'
    Invoke-Dotnet test $solution -c $Configuration --no-restore `
        --logger 'trx;LogFileName=test-results.trx' --results-directory $testResults
}

$flavors = if ($Flavor -eq 'all') { @('portable', 'framework-dependent') } else { @($Flavor) }
$commonArgs = @(
    '-c', $Configuration,
    '-r', $Runtime,
    '-p:PublishSingleFile=true',
    '-p:DebugType=none',
    "-p:Version=$Version",
    "-p:FileVersion=$fileVersion",
    "-p:InformationalVersion=$Version"
)

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$zips = @()

foreach ($f in $flavors) {
    Write-Step "Publishing $f"
    $publishDir = if ($NoZip) { Join-Path $OutputDir $f } else { Join-Path $stagingDir $f }
    if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }

    $flavorArgs = if ($f -eq 'portable') {
        @('--self-contained', 'true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')
    }
    else {
        @('--self-contained', 'false')
    }

    Invoke-Dotnet publish $appProject @commonArgs @flavorArgs -o $publishDir
    Copy-Item (Join-Path $root 'README.md') $publishDir -Force
    Copy-Item (Join-Path $root 'LICENSE') $publishDir -Force

    if (-not $NoZip) {
        $zip = Join-Path $OutputDir "ProxyOne-v$Version-$Runtime-$f.zip"
        if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
        Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zip -CompressionLevel Optimal
        $zips += Get-Item $zip
    }
}

if ($zips.Count -gt 0) {
    Write-Step 'Writing checksums'
    $zips | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name
    } | Set-Content (Join-Path $OutputDir 'SHA256SUMS.txt') -Encoding Ascii
    if (Test-Path -LiteralPath $stagingDir) { Remove-Item -LiteralPath $stagingDir -Recurse -Force }
}

Write-Step "Done. Output: $OutputDir"
Get-ChildItem $OutputDir | Format-Table Name, @{ Name = 'Size (MB)'; Expression = { '{0:N1}' -f ($_.Length / 1MB) } } -AutoSize
