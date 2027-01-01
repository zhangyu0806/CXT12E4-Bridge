# Optional Windows integration check. Uses an isolated mutex namespace, a
# disposable interactive task and a dummy resident. Never opens an input device.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$root = Split-Path $PSScriptRoot -Parent
$tag = 'CxtTest' + [Guid]::NewGuid().ToString('N')
$dir = Join-Path ([IO.Path]::GetTempPath()) $tag
$exe = Join-Path $dir 'probe.exe'
$taskCreated = $false
function Get-ProbeProcesses([string]$Argument) {
    Get-CimInstance Win32_Process -Filter "Name='probe.exe'" | Where-Object {
        $_.ExecutablePath -eq $exe -and $_.CommandLine -match ('\s' + $Argument + '(\s|$)')
    }
}
function Wait-Probe([int]$Seconds) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 800
        $w = @(Get-ProbeProcesses '--watchdog')
        $r = @(Get-ProbeProcesses '--run')
        if ($w.Count -gt 1 -or $r.Count -gt 1) { throw 'Duplicate process' }
        if ($w.Count -eq 1 -and $r.Count -eq 1) { return }
    } while ($timer.Elapsed.TotalSeconds -lt $Seconds)
    throw "Isolated pair not running after $Seconds seconds."
}
function Invoke-Probe([string]$Arg) {
    $p = Start-Process -FilePath $exe -ArgumentList $Arg -WindowStyle Hidden -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "$Arg failed: $($p.ExitCode)" }
}
try {
    New-Item -ItemType Directory -Path $dir | Out-Null
    $installer = Join-Path $root 'install\windows-home\Install-Cxt12E4Bridge.ps1'
    $ast = [Management.Automation.Language.Parser]::ParseFile($installer,[ref]$null,[ref]$null)
    foreach ($f in $ast.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -in @('Get-WatchdogArgumentString','Register-BridgeWatchdogScheduledTask')},$true)) {
        . ([scriptblock]::Create($f.Extent.Text))
    }
    foreach ($file in @('BridgeStartup.cs','BridgeWatchdog.cs')) {
        $source = [IO.File]::ReadAllText((Join-Path $root "src\Cxt1024Bridge\$file"))
        $source = $source.Replace('Cxt1024Bridge-', $tag + '-').Replace('CXT12E4Bridge\PausedLogons', $tag + '\PausedLogons').Replace('"Cxt12E4BridgeWatchdog"', '"' + $tag + '"')
        if ($source.Contains('Cxt1024Bridge-') -or $source.Contains('CXT12E4Bridge\PausedLogons')) { throw 'Isolation failed' }
        [IO.File]::WriteAllText((Join-Path $dir $file),$source)
    }
    @'
using System;
using System.Threading;
namespace Cxt1024Bridge {
    static class NativeMethods { public static void FreeConsole() {} }
    static class Logger {
        public static void Info(string s) {}
        public static void Warn(string s) {}
        public static void Error(string s,Exception e) {}
    }
    static class Probe {
        static int Main(string[] a) {
            if (a[0]=="--watchdog") return BridgeWatchdog.Run(a,false);
            if (a[0]=="--resume") return BridgeStartup.Resume();
            if (a[0]=="--watchdog-exit") return BridgeWatchdog.ExitRunningWatchdog();
            if (a[0]=="--quit" || a[0]=="--exit") {
                if (a[0]=="--quit" && !BridgeWatchdog.StopForUserExit()) return 2;
                using (var e = EventWaitHandle.OpenExisting(BridgeWatchdog.ResidentMutexName+"-done")) e.Set();
                return 0;
            }
            if (a[0]!="--run") return 3;
            using(var m=new Mutex(true,BridgeWatchdog.ResidentMutexName))
            using(var e=new EventWaitHandle(false,EventResetMode.AutoReset,BridgeWatchdog.ResidentMutexName+"-done"))
                e.WaitOne(300000);
            return 0;
        }
    }
}
'@ | Set-Content (Join-Path $dir 'Probe.cs') -Encoding UTF8
    $files = Get-ChildItem -LiteralPath $dir -Filter *.cs | Select-Object -ExpandProperty FullName
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll "/out:$exe" $files
    if ($LASTEXITCODE -ne 0) { throw 'Probe compilation failed.' }
    Register-BridgeWatchdogScheduledTask -TaskName $tag -WatchdogExecutable $exe -BridgeExecutable $exe
    $taskCreated = $true
    Start-ScheduledTask -TaskName $tag -TaskPath '\'
    Wait-Probe 15
    $original = (Get-ProbeProcesses '--run').ProcessId
    Invoke-Probe '--exit'
    Wait-Probe 42
    if ((Get-ProbeProcesses '--run').ProcessId -eq $original) { throw 'Resident was not restarted' }
    Write-Output 'PASS: resident loss recovered by real watchdog loop'
    # Simulate loss of both members with no stop signal.
    foreach ($arg in @('--watchdog','--run')) {
        foreach ($p in @(Get-ProbeProcesses $arg)) {
            $child = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue
            if ($child -and $child.Path -eq $exe) { $child.Kill(); $child.WaitForExit() }
        }
    }
    Wait-Probe 90
    Write-Output 'PASS: loss of both processes recovered by scheduler'
    Invoke-Probe '--quit'
    $stopped = (Get-Date)
    Start-Sleep -Seconds 72
    if ((Get-ScheduledTaskInfo -TaskName $tag).LastRunTime -le $stopped -or
        @(Get-ProbeProcesses '--watchdog').Count -or @(Get-ProbeProcesses '--run').Count) { throw 'Explicit quit failed' }
    Write-Output 'PASS: tray quit stays stopped through the next trigger'
    Invoke-Probe '--resume'
    Wait-Probe 15
    Invoke-Probe '--watchdog-exit'
    Invoke-Probe '--exit'
    Write-Output 'PASS: manual resume and maintenance shutdown'
}
finally {
    if ($taskCreated) { Unregister-ScheduledTask -TaskPath '\' -TaskName $tag -Confirm:$false }
    foreach ($arg in @('--watchdog','--run')) {
        foreach ($p in @(Get-ProbeProcesses $arg)) {
            $child = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue
            if ($child -and $child.Path -eq $exe) { $child.Kill(); $child.WaitForExit() }
        }
    }
    if ($tag -match '^CxtTest[a-f0-9]{32}$') {
        foreach ($key in @("HKCU:\Software\$tag\PausedLogons","HKCU:\Software\$tag")) {
            if (Test-Path -LiteralPath $key) { Remove-Item -LiteralPath $key }
        }
        foreach ($name in @('Probe.cs','BridgeStartup.cs','BridgeWatchdog.cs','probe.exe')) {
            $path = Join-Path $dir $name
            if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
        }
        if (Test-Path -LiteralPath $dir) { [IO.Directory]::Delete($dir,$false) }
    }
}
