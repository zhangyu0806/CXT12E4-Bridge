[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
# Only pin the local Hub for 12E4 Pro cold starts. No installation or firmware changes.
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
$preference = Join-Path $folder '12e4-pro-auto-hub.txt'
[IO.File]::WriteAllLines($preference, [string[]]$hashes, [Text.Encoding]::ASCII)
Write-Output "Enabled 12E4 Pro recovery for the installed CXT Hub $($version.ProductVersion)."
