using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Cxt1024Bridge
{
    // IgnoreNew keeps the minute trigger cheap while the watchdog runs. If
    // both processes vanish, only a deliberate quit suppresses the next start.
    internal static class BridgeStartup
    {
        private const string PauseKey = @"Software\CXT12E4Bridge\PausedLogons";
        private const string TaskName = "Cxt12E4BridgeWatchdog";

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int informationClass,
            IntPtr buffer, int size, out int returned);

        // TokenLogonSid identifies the interactive logon, unlike a process ID
        // or a desktop session number which Windows can reuse after sign-out.
        private static string LogonKey()
        {
            const int TokenLogonSid = 28;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                int size;
                GetTokenInformation(identity.Token, TokenLogonSid, IntPtr.Zero, 0, out size);
                if (size < 2 * IntPtr.Size || size > 65536) throw new Win32Exception();
                IntPtr data = Marshal.AllocHGlobal(size);
                try
                {
                    if (!GetTokenInformation(identity.Token, TokenLogonSid, data, size, out size))
                        throw new Win32Exception();
                    if (Marshal.ReadInt32(data) != 1) throw new InvalidOperationException("No unique interactive logon.");
                    return new SecurityIdentifier(Marshal.ReadIntPtr(data, IntPtr.Size)).Value;
                }
                finally { Marshal.FreeHGlobal(data); }
            }
        }

        internal static bool Paused()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(PauseKey))
                return key != null && key.GetValue(LogonKey()) != null;
        }

        internal static void SetPaused(bool paused)
        {
            if (paused)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(PauseKey,
                    RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile))
                    key.SetValue(LogonKey(), 1, RegistryValueKind.DWord);
            }
            else
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PauseKey, true))
                    if (key != null) key.DeleteValue(LogonKey(), false);
            }
        }

        private sealed class Manifest
        {
            public string executable { get; set; }
            public string watchdogScheduledTask { get; set; }
            public bool scheduledTask { get; set; }
        }

        internal static bool Managed(string executable)
        {
            string path = Path.Combine(Path.GetDirectoryName(executable), "install-manifest.json");
            if (!File.Exists(path)) return false;
            var manifest = new JavaScriptSerializer().Deserialize<Manifest>(File.ReadAllText(path));
            return manifest != null && manifest.scheduledTask && manifest.watchdogScheduledTask == TaskName &&
                string.Equals(manifest.executable, executable, StringComparison.OrdinalIgnoreCase);
        }

        internal static int Resume()
        {
            SetPaused(false);
            // Only trigger the registered action. Never make the agent terminal
            // the parent of the long-lived watchdog or resident.
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                "/Run /TN " + TaskName) { UseShellExecute = false, CreateNoWindow = true };
            using (Process request = Process.Start(info))
            {
                if (!request.WaitForExit(10000)) throw new TimeoutException("Task Scheduler did not respond.");
                if (request.ExitCode != 0) Logger.Warn("Bridge task start request failed. Check the Windows installation.");
                return request.ExitCode;
            }
        }
    }
}
