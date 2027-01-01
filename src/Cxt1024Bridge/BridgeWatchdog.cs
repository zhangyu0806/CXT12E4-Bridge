using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    internal static class BridgeWatchdog
    {
        internal const string ResidentMutexName = "Local\\Cxt1024Bridge-5754-C401";
        private const string WatchdogMutexName = "Local\\Cxt1024Bridge-Watchdog-5754-C401";
        private const string WatchdogExitEventName = "Local\\Cxt1024Bridge-Watchdog-Exit";
        private const int WatchdogIntervalMilliseconds = 30000;

        internal static int Run(string[] args, bool once)
        {
            if (!once) NativeMethods.FreeConsole();
            string bridgeExecutable = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1])
                ? Path.GetFullPath(args[1])
                : Path.GetFullPath(Application.ExecutablePath);
            if (!File.Exists(bridgeExecutable))
                throw new FileNotFoundException("Bridge executable is missing.", bridgeExecutable);

            if (once)
            {
                EnsureBridgeRunning(bridgeExecutable);
                return 0;
            }

            bool created;
            using (var mutex = new Mutex(true, WatchdogMutexName, out created))
            using (var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WatchdogExitEventName))
            {
                if (!created)
                {
                    Logger.Warn("A second bridge watchdog instance was rejected.");
                    return 4;
                }

                if (args.Length > 2 && args[2] == "--scheduled" && BridgeStartup.Paused()) return 0;
                Logger.Info("Bridge watchdog started. target=" + bridgeExecutable);
                do
                {
                    try
                    {
                        EnsureBridgeRunning(bridgeExecutable);
                    }
                    catch (Exception ex)
                    {
                        // A transient Dropbox/file-system or process-start failure must
                        // not kill the watchdog. Keep the supervisor alive and retry on
                        // the next interval so the Bridge can recover automatically.
                        Logger.Error("Bridge watchdog health check failed; will retry.", ex);
                    }
                } while (!exitEvent.WaitOne(WatchdogIntervalMilliseconds));
                Logger.Info("Bridge watchdog stopped.");
            }

            return 0;
        }

        internal static int ExitRunningWatchdog()
        {
            BridgeStartup.SetPaused(true);
            return SignalStop();
        }

        private static int SignalStop()
        {
            try
            {
                using (EventWaitHandle exitEvent = EventWaitHandle.OpenExisting(WatchdogExitEventName))
                    exitEvent.Set();
                Console.WriteLine("Exit signal sent to the running bridge watchdog.");
                return 0;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Console.WriteLine("No running bridge watchdog instance was found.");
                return 3;
            }
        }

        internal static bool StopForUserExit()
        {
            // Mark before looking for the mutex: a scheduled start can race
            // tray quit even when the old supervisor has already died.
            BridgeStartup.SetPaused(true);
            bool stopped = false;
            try { return stopped = WaitForStop(); }
            finally { if (!stopped) BridgeStartup.SetPaused(false); }
        }

        private static bool WaitForStop()
        {
            Mutex watchdog;
            try
            {
                watchdog = Mutex.OpenExisting(WatchdogMutexName);
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return true;
            }

            using (watchdog)
            {
                // Keep the resident alive until the supervisor has actually
                // stopped. A signal alone can race an in-flight health check
                // and allow it to restart the resident during teardown.
                SignalStop();
                bool acquired = false;
                try
                {
                    try { acquired = watchdog.WaitOne(3000); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired)
                        Logger.Warn("Explicit Bridge exit cancelled because the watchdog did not stop within 3000ms.");
                    return acquired;
                }
                finally
                {
                    if (acquired)
                        watchdog.ReleaseMutex();
                }
            }
        }

        private static void EnsureBridgeRunning(string bridgeExecutable)
        {
            if (IsResidentBridgeRunning())
                return;

            var startInfo = new ProcessStartInfo(bridgeExecutable, "--run");
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            string directory = Path.GetDirectoryName(bridgeExecutable);
            if (!string.IsNullOrEmpty(directory))
                startInfo.WorkingDirectory = directory;

            Process process = Process.Start(startInfo);
            string pid = process == null ? "unknown" : process.Id.ToString(CultureInfo.InvariantCulture);
            if (process != null)
                process.Dispose();
            Logger.Info("Bridge watchdog started resident Bridge. pid=" + pid + " target=" + bridgeExecutable);
        }

        private static bool IsResidentBridgeRunning()
        {
            // Only --run holds this session-local mutex. A health check, a
            // settings command or a Bridge on another desktop cannot mask a loss.
            try
            {
                using (Mutex.OpenExisting(ResidentMutexName)) return true;
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
        }
    }
}
