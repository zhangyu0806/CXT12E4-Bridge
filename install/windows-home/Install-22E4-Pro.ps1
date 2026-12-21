[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$EnableHubRecovery,
    [switch]$InstallWslIntegrations,
    [string]$InstallDirectory = ''
)
$ErrorActionPreference = 'Stop'
# This explicit preference-only mode does not install or restart anything.
if ($EnableHubRecovery) {
    if ($CheckOnly -or $InstallWslIntegrations -or $InstallDirectory) {
        throw 'Use -EnableHubRecovery alone.'
    }
    $hub = Join-Path $env:LOCALAPPDATA 'Programs\CXT Hub'
    $exe = Join-Path $hub 'CXT Hub.exe'
    $app = Join-Path $hub 'resources\app.asar'
    $version = (Get-Item -LiteralPath $exe).VersionInfo
    if ($version.ProductName -ne 'CXT Hub' -or $version.CompanyName -ne 'CXT') {
        throw 'Expected the installed CXT Hub for this Windows user.'
    }
    $hashes = @((Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash,
                (Get-FileHash -LiteralPath $app -Algorithm SHA256).Hash)
    $folder = Join-Path $env:LOCALAPPDATA 'Cxt1024Bridge'
    [void][IO.Directory]::CreateDirectory($folder)
    $preference = Join-Path $folder '22e4-pro-auto-hub.txt'
    [IO.File]::WriteAllLines($preference, [string[]]$hashes, [Text.Encoding]::ASCII)
    Write-Output "Enabled 22E4 Pro recovery for the installed CXT Hub $($version.ProductVersion)."
    return
}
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
