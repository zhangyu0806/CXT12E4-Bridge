[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$InstallWslIntegrations,
    [string]$InstallDirectory = ''
)
$ErrorActionPreference = 'Stop'
function Assert-Single22E4Pro {
    $devices = @(Get-PnpDevice -PresentOnly | Where-Object {
        $_.InstanceId -match '^USB\\VID_5754&PID_(12E4|22E4|C401)\\'
    })
    if ($devices.Count -ne 1 -or $devices[0].InstanceId -notmatch '^USB\\VID_5754&PID_22E4\\' -or $devices[0].Status -ne 'OK') {
        throw 'Connect only the USB 22E4 Pro (5754:22E4). No installation or hardware changes made.'
    }
}
Assert-Single22E4Pro
$root = if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'build.ps1')) {
    $PSScriptRoot
} else {
    [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
}
& (Join-Path $root 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'USB check build failed.' }
& (Join-Path $root 'outputs\Cxt12E4Bridge.exe') --check-22e4
if ($LASTEXITCODE -ne 0) { throw 'See install/windows-home/22E4-Pro.md before installation.' }
if ($CheckOnly) { return }
Assert-Single22E4Pro
& (Join-Path $root 'install\windows-home\Install-Cxt12E4Bridge.ps1') -InstallDirectory $InstallDirectory -InstallWslIntegrations:$InstallWslIntegrations
