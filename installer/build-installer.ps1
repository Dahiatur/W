param(
    [switch]$SelfContained,
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$Version = "0.11.0"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$AppProj = Join-Path $RepoRoot "src\EdgeWidgets.App\EdgeWidgets.App.csproj"
$Mode = if ($SelfContained) { "self-contained" } else { "framework-dependent" }
$PublishDir = Join-Path $RepoRoot "artifacts\publish\$Mode"

if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }

$scFlag = if ($SelfContained) { "true" } else { "false" }
Write-Host "Publishing EdgeWidgets ($Mode, $Runtime)..."
dotnet publish $AppProj `
    -c $Configuration `
    -r $Runtime `
    --self-contained $scFlag `
    -p:PublishSingleFile=false `
    -p:Version=$Version `
    -m:1 --disable-build-servers `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$IsccCandidates = @(
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) }

$Iscc = $IsccCandidates | Select-Object -First 1
if (-not $Iscc) { throw "Inno Setup 6 (ISCC.exe) not found." }

$ScDef = if ($SelfContained) { "1" } else { "0" }
$IssPath = Join-Path $PSScriptRoot "EdgeWidgets.iss"
Write-Host "Building installer with $Iscc..."
& $Iscc "/DMyAppVersion=$Version" "/DSelfContained=$ScDef" "/DPublishDir=$PublishDir" $IssPath
if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed with exit code $LASTEXITCODE" }

Write-Host "Done. Installer written to $(Join-Path $RepoRoot 'dist')"
