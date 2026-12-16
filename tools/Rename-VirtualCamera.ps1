<#
.SYNOPSIS
    Makes the Softcam virtual camera (used by Corbie and by the original Vision) appear as "Corbie Virtual Camera" in Teams, Zoom, Meet, Discord, Telegram, OBS ...

.DESCRIPTION
    The virtual camera is the Softcam DirectShow filter. softcam.dll registers it as "DirectShow Softcam";
    this script changes only the display name (the FriendlyName value of the filter's registration), nothing else.
    Writing to HKEY_LOCAL_MACHINE needs administrator rights: run the script normally and Windows shows its usual
    UAC prompt. The installer runs it with -NoElevate (it is already elevated).

    Programs read the name when they start, so restart Teams / Zoom / the browser afterwards.
    Registering softcam.dll again (regsvr32) puts the stock name back; run this script once more then.

.PARAMETER Name
    The name to show. Default: Corbie Virtual Camera.

.PARAMETER Restore
    Go back to the stock name, "DirectShow Softcam".

.PARAMETER NoElevate
    Do not offer to elevate; fail if not already running as administrator.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\Rename-VirtualCamera.ps1
#>
[CmdletBinding()]
param(
    [string]$Name = 'Corbie Virtual Camera',
    [switch]$Restore,
    [switch]$NoElevate
)

$ErrorActionPreference = 'Stop'

$stockName = 'DirectShow Softcam'
$filterClsid = '{AEF3B972-5FA5-4647-9571-358EB472BC9E}'
$instancesKey = 'SOFTWARE\Classes\CLSID\{860BB310-5D01-11d0-BD3B-00A0C911CE86}\Instance'

if ($Restore) { $Name = $stockName }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin = ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    if ($NoElevate) { throw 'Administrator rights are required to rename the virtual camera.' }

    Write-Host 'Renaming the virtual camera needs administrator rights - confirm the Windows prompt.'
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Name', "`"$Name`"")
    Start-Process -FilePath (Get-Process -Id $PID).Path -ArgumentList $arguments -Verb RunAs -Wait
    return
}

try {
    # Always the 64-bit registry view: that is where regsvr32 (64-bit) registered softcam.dll, even if this
    # script is started from a 32-bit PowerShell.
    $hklm = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
    $instances = $hklm.OpenSubKey($instancesKey, $true)
    $renamed = 0

    if ($instances) {
        foreach ($subKey in $instances.GetSubKeyNames()) {
            $instance = $instances.OpenSubKey($subKey, $true)
            if ($instance.GetValue('CLSID') -eq $filterClsid) {
                $previous = $instance.GetValue('FriendlyName')
                $instance.SetValue('FriendlyName', $Name, [Microsoft.Win32.RegistryValueKind]::String)
                Write-Host "Virtual camera: '$previous' -> '$Name'"
                $renamed++
            }
            $instance.Close()
        }
    }

    if ($renamed -eq 0) {
        throw "The virtual camera is not registered. Register it first (elevated prompt): regsvr32 `"<Corbie folder>\softcam.dll`""
    }

    Write-Host 'Done. Restart Teams / Zoom / your browser so they pick up the new name.'
}
catch {
    Write-Host "Failed: $($_.Exception.Message)" -ForegroundColor Red
    if (-not $NoElevate) { Read-Host 'Press Enter to close' }
    exit 1
}

if (-not $NoElevate) { Read-Host 'Press Enter to close' }
