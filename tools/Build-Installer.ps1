<#
.SYNOPSIS
    Builds the Windows installer: artifacts\Corbie-Setup-<version>.exe

.DESCRIPTION
    1. Publishes Corbie for Windows x64 (Release, self-contained) into artifacts\pc. The .NET runtime is part of the
       publish, so nothing has to be installed for it on the target PC.
    2. Checks that everything the app needs is in that folder (AI models, virtual camera filter, native libraries).
    3. Downloads Microsoft's Visual C++ Redistributable (x64) once into artifacts\redist and checks its signature.
       The installer runs it only on PCs that do not have a recent runtime: onnxruntime.dll and the virtual camera
       filter softcam.dll need it, and the filter is loaded by other programs (Teams, Zoom, ...), so it has to be
       installed system-wide - app-local copies would not help.
    4. Compiles installer\corbie.iss with Inno Setup 6.

    Needs the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup). Run it from any folder:

        powershell -ExecutionPolicy Bypass -File tools\Build-Installer.ps1

.PARAMETER Version
    x.y.z. Default: the <Version> in Directory.Build.props. (The in-app updater only understands x.y.z.)

.PARAMETER PublishDir
    Where the publish goes. Default: artifacts\pc. A folder inside artifacts\ is emptied first; any other folder is not.

.PARAMETER InnoSetup
    Path to ISCC.exe. Default: the ISCC environment variable, PATH, then the usual install locations.

.PARAMETER SkipPublish
    Reuse what is already in PublishDir.

.PARAMETER AllowPlaceholderOwner
    Build although src\Vision.Desktop\AppLinks.cs still has the placeholder GitHub owner. Only for local test builds:
    the updater and the About link of such a build point nowhere.

.PARAMETER NoRedist
    Build an installer without the Visual C++ runtime. It then only works on PCs that already have it.
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$PublishDir,
    [string]$InnoSetup,
    [switch]$SkipPublish,
    [switch]$AllowPlaceholderOwner,
    [switch]$NoRedist
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
if (-not $PublishDir) { $PublishDir = Join-Path $artifacts 'pc' }
$PublishDir = [IO.Path]::GetFullPath($PublishDir)

function Find-Tool([string]$name, [string[]]$candidates) {
    $command = Get-Command $name -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) { return $candidate }
    }
    return $null
}

# A dotnet.exe that has an SDK. The one first on PATH may be a runtime-only install (no "publish").
function Find-DotnetSdk {
    $candidates = @(Get-Command dotnet -All -ErrorAction SilentlyContinue | ForEach-Object { $_.Source })
    $candidates += $(if ($env:DOTNET_ROOT) { Join-Path $env:DOTNET_ROOT 'dotnet.exe' })
    $candidates += Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    $candidates += Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
    foreach ($candidate in $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique) {
        $env:DOTNET_ROOT = Split-Path -Parent $candidate
        $sdks = @(& $candidate --list-sdks 2>$null)
        if ($LASTEXITCODE -eq 0 -and $sdks.Count -gt 0) { return $candidate }
    }
    return $null
}

# --- version -----------------------------------------------------------------------------------------------------
if (-not $Version) {
    $props = [xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)
    $Version = @($props.Project.PropertyGroup | Where-Object { $_.Version } | ForEach-Object { $_.Version })[0]
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$Version' is not of the form x.y.z." }
Write-Host "Corbie $Version"

# --- where the build lives on GitHub (updater and About link read the same constants) --------------------------------
$links = Get-Content -LiteralPath (Join-Path $root 'src\Vision.Desktop\AppLinks.cs') -Raw
$owner = [regex]::Match($links, 'Owner\s*=\s*"([^"]+)"').Groups[1].Value
$repository = [regex]::Match($links, 'Repository\s*=\s*"([^"]+)"').Groups[1].Value
if (-not $owner -or -not $repository) { throw 'Could not read Owner and Repository from src\Vision.Desktop\AppLinks.cs.' }
if ($owner -like '__*' -and -not $AllowPlaceholderOwner) {
    throw 'src\Vision.Desktop\AppLinks.cs still has the placeholder owner. Set Owner to the GitHub account that hosts the repository (or pass -AllowPlaceholderOwner for a local test build).'
}

# --- publish -----------------------------------------------------------------------------------------------------
if (-not $SkipPublish) {
    $dotnet = Find-DotnetSdk
    if (-not $dotnet) { throw 'The .NET SDK was not found. Install the .NET 10 SDK from https://dot.net' }
    Write-Host "Using $dotnet"

    if ($PublishDir.StartsWith($artifacts + '\', [StringComparison]::OrdinalIgnoreCase)) {
        if (Test-Path -LiteralPath $PublishDir) { Remove-Item -LiteralPath $PublishDir -Recurse -Force }
    }
    elseif (Test-Path -LiteralPath $PublishDir) {
        Write-Warning "$PublishDir is outside artifacts\ and is not emptied first; files from an older publish may stay in it."
    }

    Write-Host 'Publishing (self-contained, win-x64, Release) ...'
    & $dotnet publish (Join-Path $root 'src\Vision.Desktop\Vision.Desktop.csproj') `
        -c Release -r win-x64 --self-contained true -o $PublishDir -p:Version=$Version `
        -p:DebugType=none -p:DebugSymbols=false --nologo     # no symbols: the installer does not ship them, and they carry build paths
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)." }
}

$required = @(
    'Corbie.exe', 'coreclr.dll', 'softcam.dll', 'OpenCvSharpExtern.dll', 'onnxruntime.dll', 'DirectML.dll',
    'Assets\Models\rvm_mobilenetv3_fp32.onnx',
    'Assets\Models\palm_detection_mediapipe_2023feb.onnx',
    'Assets\Models\handpose_estimation_mediapipe_2023feb.onnx',
    'Assets\Backgrounds\black.png')
$missing = @($required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $PublishDir $_)) })
if ($missing.Count -gt 0) { throw "The publish folder is incomplete, missing: $($missing -join ', ')" }

# --- Visual C++ runtime ------------------------------------------------------------------------------------------
$iscArguments = @("/DAppVersion=$Version", "/DPublishDir=$PublishDir", "/DAppUrl=https://github.com/$owner/$repository", '/Qp')

if ($NoRedist) {
    Write-Warning 'Building without the Visual C++ runtime: the installer only works on PCs that already have it.'
}
else {
    $redist = Join-Path $artifacts 'redist\vc_redist.x64.exe'
    if (-not (Test-Path -LiteralPath $redist)) {
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $redist) | Out-Null
        $download = "$redist.download"
        Write-Host 'Downloading the Visual C++ Redistributable (x64) from Microsoft ...'
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri 'https://aka.ms/vc14/vc_redist.x64.exe' -OutFile $download -UseBasicParsing
        Move-Item -LiteralPath $download -Destination $redist -Force
    }

    $signature = Get-AuthenticodeSignature -LiteralPath $redist
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
        Remove-Item -LiteralPath $redist -Force
        throw "artifacts\redist\vc_redist.x64.exe is not signed by Microsoft (status $($signature.Status)); it was deleted. Run the script again."
    }
    Write-Host "Visual C++ runtime $((Get-Item -LiteralPath $redist).VersionInfo.FileVersion), signature valid"
    $iscArguments += "/DRedistFile=$redist"
}

# --- installer ---------------------------------------------------------------------------------------------------
$iscc = $InnoSetup
if (-not $iscc) {
    $iscc = Find-Tool 'ISCC.exe' @(
        $env:ISCC,
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'))
}
if (-not $iscc -or -not (Test-Path -LiteralPath $iscc)) {
    throw 'Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup   (or pass -InnoSetup <path to ISCC.exe>)'
}

Write-Host "Compiling the installer with $iscc ..."
& $iscc @iscArguments (Join-Path $root 'installer\corbie.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed (exit code $LASTEXITCODE)." }

$setup = Join-Path $artifacts "Corbie-Setup-$Version.exe"
if (-not (Test-Path -LiteralPath $setup)) { throw "Inno Setup finished but $setup does not exist." }
$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
Set-Content -LiteralPath "$setup.sha256" -Value "$hash  $(Split-Path -Leaf $setup)" -Encoding ASCII

Write-Host ''
Write-Host "Installer: $setup"
Write-Host ('Size:      {0:N1} MB' -f ((Get-Item -LiteralPath $setup).Length / 1MB))
Write-Host "SHA-256:   $hash"
Write-Host 'The installer is not code-signed: Windows SmartScreen may warn when it is downloaded from the internet.'
