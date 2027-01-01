[CmdletBinding()]
param(
    [string]$InstallDirectory = '',
    [switch]$SkipAutoStartCheck,
    [switch]$SkipProcessCheck
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))

function Test-CurrentBridgeAccount {
    param([string]$Name)
    if ([string]::IsNullOrWhiteSpace($Name)) { return $false }
    $current = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    if ($Name -eq $current) { return $true }
    try { return ([Security.Principal.NTAccount]::new($Name).Translate([Security.Principal.SecurityIdentifier]).Value -eq $current) }
    catch { return $false }
}

if ([string]::IsNullOrWhiteSpace($InstallDirectory)) {
    $InstallDirectory = Join-Path $repositoryRoot 'outputs\home-runtime'
}

$InstallDirectory = [IO.Path]::GetFullPath($InstallDirectory)
$executable = Join-Path $InstallDirectory 'Cxt12E4Bridge.exe'
$watchdog = Join-Path $InstallDirectory 'Cxt12E4Watchdog.exe'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$runValueName = 'Cxt12E4Bridge'
$startupFolder = [Environment]::GetFolderPath('Startup')
$startupShortcutName = 'Cxt12E4BridgeWatchdog.lnk'
$startupShortcutPath = Join-Path $startupFolder $startupShortcutName
$expectedWatchdogArguments = '--watchdog "{0}" --scheduled' -f $executable
$retiredScheduledTaskName = 'Cxt12E4Bridge'
$watchdogScheduledTaskName = 'Cxt12E4BridgeWatchdog'

if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "Installed Bridge is missing: $executable"
}
if (-not (Test-Path -LiteralPath $watchdog -PathType Leaf)) {
    throw "Installed Bridge watchdog is missing: $watchdog"
}

$selfTestProcess = Start-Process -FilePath $executable -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
if ($selfTestProcess.ExitCode -ne 0) {
    throw "Installed Bridge self-test failed with exit code $($selfTestProcess.ExitCode)."
}

if (-not $SkipAutoStartCheck) {
    if ((Get-ItemProperty -LiteralPath $runKey -Name $runValueName -ErrorAction SilentlyContinue) -or
        (Test-Path -LiteralPath $startupShortcutPath) -or
        (Get-ScheduledTask -TaskPath '\' -TaskName $retiredScheduledTaskName -ErrorAction SilentlyContinue)) {
        throw 'Competing Bridge startup entry detected. Update this installation.'
    }
    $task = Get-ScheduledTask -TaskPath '\' -TaskName $watchdogScheduledTaskName -ErrorAction Stop
    if (@($task.Actions).Count -ne 1 -or $task.Actions[0].Execute -ne $watchdog -or
        $task.Actions[0].Arguments -ne $expectedWatchdogArguments -or
        $task.Actions[0].WorkingDirectory -ne (Split-Path -Parent $watchdog)) {
        throw 'Watchdog scheduled task action mismatch.'
    }
    $logon = @($task.Triggers | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_TaskLogonTrigger' })
    $timer = @($task.Triggers | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_TaskTimeTrigger' })
    if (@($task.Triggers).Count -ne 2 -or $logon.Count -ne 1 -or $timer.Count -ne 1 -or
        !$logon[0].Enabled -or !$timer[0].Enabled -or $timer[0].EndBoundary -or $logon[0].EndBoundary -or
        $timer[0].Repetition.Interval -ne 'PT1M' -or $timer[0].Repetition.Duration -or
        !(Test-CurrentBridgeAccount $logon[0].UserId) -or !(Test-CurrentBridgeAccount $task.Principal.UserId) -or
        $task.Principal.LogonType -ne 'Interactive' -or $task.Principal.RunLevel -ne 'Limited') {
        throw 'Expected one interactive logon and one indefinite minute trigger for the current user.'
    }
    $s = $task.Settings
    if (!$s.Enabled -or !$s.AllowDemandStart -or !$s.StartWhenAvailable -or $s.ExecutionTimeLimit -ne 'PT0S' -or
        $s.MultipleInstances -ne 'IgnoreNew' -or $s.DisallowStartIfOnBatteries -or $s.StopIfGoingOnBatteries) {
        throw 'Watchdog task settings are not suitable for continuous operation.'
    }
    if (!$SkipProcessCheck -and $task.State -ne 'Running') { throw 'Scheduled watchdog is not running.' }
}

$residentProcesses = @(
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue |
        Where-Object { $_.ExecutablePath -eq $executable -and $_.CommandLine -match '\s--run\s*$' }
)
$watchdogProcesses = @(
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue |
        Where-Object { $_.ExecutablePath -eq $watchdog -and ([string]$_.CommandLine).EndsWith($expectedWatchdogArguments,[StringComparison]::OrdinalIgnoreCase) }
)
if (-not $SkipProcessCheck -and $residentProcesses.Count -ne 1) {
    throw "Expected exactly one installed Bridge resident process, found $($residentProcesses.Count)."
}
if (-not $SkipProcessCheck -and -not $SkipAutoStartCheck -and $watchdogProcesses.Count -ne 1) {
    throw "Expected exactly one installed Bridge watchdog process, found $($watchdogProcesses.Count)."
}

[pscustomobject]@{
    Verified = $true
    Executable = $executable
    SHA256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $executable).Hash
    WatchdogExecutable = $watchdog
    WatchdogSHA256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $watchdog).Hash
    StartupMode = $(if ($SkipAutoStartCheck) { 'not checked' } else { 'TaskScheduler' })
    RecoveryInterval = $(if ($SkipAutoStartCheck) { 'not checked' } else { $timer[0].Repetition.Interval })
    TaskState = $(if ($SkipAutoStartCheck) { 'not checked' } else { $task.State })
    WatchdogScheduledTask = $(if ($SkipAutoStartCheck) { 'not checked' } else { $watchdogScheduledTaskName })
    ProcessCount = $residentProcesses.Count
    ProcessIds = (@($residentProcesses | Select-Object -ExpandProperty ProcessId) -join ',')
    WatchdogProcessCount = $watchdogProcesses.Count
    WatchdogProcessIds = (@($watchdogProcesses | Select-Object -ExpandProperty ProcessId) -join ',')
    LogPath = (Join-Path $env:LOCALAPPDATA 'Cxt1024Bridge\bridge.log')
} | Format-List
