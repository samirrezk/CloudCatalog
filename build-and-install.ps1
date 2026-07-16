<#
.SYNOPSIS
    Build and install the CloudCatalog Civil 3D plugin bundle.

.DESCRIPTION
    1. Publishes CloudCatalog.dll and CloudCatalog.Core.dll into bundle\CloudCatalog.bundle\Contents\
    2. Copies the bundle to the Autodesk ApplicationPlugins folder

.PARAMETER Configuration
    Build configuration. Default: Release

.PARAMETER InstallScope
    User    - installs to %APPDATA%\Autodesk\ApplicationPlugins (default, no admin required)
    Machine - installs to %ProgramFiles%\Autodesk\ApplicationPlugins (requires admin)

.PARAMETER IncludeNet10
    Also publish a net10.0-windows build for Civil 3D 2027.
    Requires the .NET 10 SDK.

.EXAMPLE
    .\build-and-install.ps1

.EXAMPLE
    .\build-and-install.ps1 -InstallScope Machine

.EXAMPLE
    .\build-and-install.ps1 -IncludeNet10 $true
#>

[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [ValidateSet("User", "Machine")]
    [string]$InstallScope = "User",

    [bool]$IncludeNet10 = $false
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "src\CloudCatalog\CloudCatalog.csproj"
$bundleRoot = Join-Path $root "bundle\CloudCatalog.bundle"
$bundleContents = Join-Path $bundleRoot "Contents"

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host $Message -ForegroundColor Cyan
}

function Publish-PluginTarget(
    [string]$TargetFramework,
    [string]$BundleFolder
) {
    $outputDir = Join-Path $bundleContents $BundleFolder
    if (Test-Path $outputDir) {
        Remove-Item $outputDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

    Write-Host "  Publishing $TargetFramework -> $outputDir"

    dotnet publish $project `
        -c $Configuration `
        -f $TargetFramework `
        -p:Platform=x64 `
        -p:CopyLocalLockFileAssemblies=true `
        -p:IncludeNet10=$IncludeNet10 `
        -o $outputDir

    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed for $TargetFramework."
    }

    $requiredFiles = @(
        "CloudCatalog.dll",
        "CloudCatalog.Core.dll"
    )

    foreach ($file in $requiredFiles) {
        $path = Join-Path $outputDir $file
        if (-not (Test-Path $path)) {
            throw "Expected bundle file was not produced: $path"
        }
    }
}

Push-Location $root
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw ".NET SDK not found. Install the .NET 8 SDK and retry."
    }

    if (-not (Test-Path $project)) {
        throw "Plugin project not found: $project"
    }

    if (-not (Test-Path (Join-Path $bundleRoot "PackageContents.xml"))) {
        throw "Bundle manifest not found: $bundleRoot\PackageContents.xml"
    }

    Write-Step "Restoring NuGet packages..."
    dotnet restore $project -p:Platform=x64 -p:IncludeNet10=$IncludeNet10
    if ($LASTEXITCODE -ne 0) { throw "Restore failed." }

    Write-Step "Publishing plugin binaries into bundle..."
    Publish-PluginTarget -TargetFramework "net8.0-windows" -BundleFolder "net8"

    if ($IncludeNet10) {
        Publish-PluginTarget -TargetFramework "net10.0-windows" -BundleFolder "net10"
    }

    Write-Step "Installing bundle to ApplicationPlugins..."
    $pluginsRoot = if ($InstallScope -eq "Machine") {
        Join-Path $env:ProgramFiles "Autodesk\ApplicationPlugins"
    } else {
        Join-Path $env:APPDATA "Autodesk\ApplicationPlugins"
    }

    if (-not (Test-Path $pluginsRoot)) {
        New-Item -ItemType Directory -Path $pluginsRoot -Force | Out-Null
    }

    $bundleTarget = Join-Path $pluginsRoot "CloudCatalog.bundle"
    $oldBundle = Join-Path $pluginsRoot "FormaPipeCatalogSync.bundle"

    if (Test-Path $oldBundle) {
        Remove-Item $oldBundle -Recurse -Force
        Write-Host "Removed legacy bundle: $oldBundle" -ForegroundColor Yellow
    }

    if (Test-Path $bundleTarget) {
        Remove-Item $bundleTarget -Recurse -Force
    }

    Copy-Item $bundleRoot $bundleTarget -Recurse

    Write-Host ""
    Write-Host "Installed to: $bundleTarget" -ForegroundColor Green
    Write-Host "Restart Civil 3D to load the updated plugin." -ForegroundColor Green
    Write-Host ""
    Write-Host "Commands:" -ForegroundColor Green
    Write-Host "  SETCLOUDCATALOG   - sync pipe and pressure catalogs from the active Forma project"
    Write-Host "  CHECKCLOUDCATALOG - show detected catalog paths and GUIDs"
}
finally {
    Pop-Location
}
