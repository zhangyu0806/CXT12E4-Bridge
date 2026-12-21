using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Cxt1024Bridge
{
    // One owner, the USB button worker. A normal attach never starts another app.
    internal sealed class Pro22Recovery : IDisposable
    {
        internal const int TimeoutMs = 180000;
        private readonly Func<IPro22Hub> _launch;
        private IPro22Hub _owned;
        private string _path;
        private int _refusals;
        private bool _attempted;
        private long _started;

        private readonly bool _log;

        internal Pro22Recovery(Func<IPro22Hub> launch, bool log = false)
        {
            _launch = launch;
            _log = log;
        }

        internal void Observe(string path, Pro22Status result, long now)
        {
            if (_path != path)
            {
                Reset();
                _path = path;
            }
            if (path == null) return;
            if (_owned != null && (!_owned.StillBackground() || now - _started >= TimeoutMs))
            {
                if (_log && now - _started >= TimeoutMs)
                    Logger.Warn("22E4 Pro Hub recovery timed out. No repeat launch until reconnect.");
                Release();
            }
            if (result == Pro22Status.Ready)
            {
                if (_log && _attempted) Logger.Info("22E4 Pro configuration readable again. Keymap verified.");
                Reset();
                return;
            }
            if (result != Pro22Status.HubRequired)
            {
                _refusals = 0;
                if (result == Pro22Status.Incompatible) Release();
                return;
            }
            if (_attempted || ++_refusals < 2) return;
            _attempted = true;
            _started = now;
            if (_log) Logger.Info("22E4 Pro refused capability query twice (FF 25). Checking Hub recovery.");
            _owned = _launch();
        }

        private void Release()
        {
            var owned = _owned;
            _owned = null;
            if (owned != null) owned.Dispose();
        }

        private void Reset()
        {
            Release();
            _attempted = false;
            _refusals = 0;
            _path = null;
        }

        public void Dispose() { Reset(); }
    }

    internal interface IPro22Hub : IDisposable
    {
        bool StillBackground();
    }

    // This build of CXT Hub has no unattended exit command. Only a hidden
    // instance we launched ourselves can be stopped. Never adopt a running Hub.
    internal sealed class Pro22Hub : IPro22Hub
    {
        internal const string Preference = "22e4-pro-auto-hub.txt";
        private readonly Process _process;
        private bool _released;

        private Pro22Hub(Process process) { _process = process; }

        internal static bool Running()
        {
            Process[] hubs = Process.GetProcessesByName("CXT Hub");
            foreach (var hub in hubs) hub.Dispose();
            return hubs.Length > 0;
        }

        private static string Digest(string file)
        {
            using (var stream = File.OpenRead(file))
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
        }

        internal static bool Approved(string preference, string exe, string resources)
        {
            if (!File.Exists(preference) || new FileInfo(preference).Length > 256 ||
                !File.Exists(exe) || !File.Exists(resources)) return false;
            string[] pins = File.ReadAllLines(preference);
            return pins.Length == 2 &&
                string.Equals(pins[0], Digest(exe), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(pins[1], Digest(resources), StringComparison.OrdinalIgnoreCase);
        }

        internal static IPro22Hub Start()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "CXT Hub");
                string exe = Path.Combine(dir, "CXT Hub.exe");
                string preference = Path.Combine(Path.GetDirectoryName(Logger.LogPath), Preference);
                if (!Approved(preference, exe, Path.Combine(dir, "resources", "app.asar")))
                {
                    Logger.Warn("22E4 Pro automatic Hub recovery disabled, Hub missing or changed. Open CXT Hub once to initialize.");
                    return null;
                }
                if (Running())
                {
                    Logger.Info("22E4 Pro found an existing CXT Hub. Leaving it to the user.");
                    return null;
                }
                var start = new ProcessStartInfo(exe, "--autostart")
                {
                    UseShellExecute = false, WorkingDirectory = dir, CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                var process = Process.Start(start);
                if (process == null) return null;
                Logger.Info("22E4 Pro started a background CXT Hub for this connection.");
                return new Pro22Hub(process);
            }
            catch (Exception ex)
            {
                Logger.Warn("22E4 Pro Hub startup failed: " + ex.Message);
                return null;
            }
        }

        public bool StillBackground()
        {
            if (_released) return false;
            try
            {
                _process.Refresh();
                if (!_process.HasExited && _process.MainWindowHandle == IntPtr.Zero) return true;
                if (!_process.HasExited) Logger.Info("22E4 Pro Hub opened by user. Leaving it running.");
            }
            catch (Exception ex) { Logger.Warn("22E4 Pro Hub ownership unavailable: " + ex.Message); }
            _released = true;
            return false;
        }

        public void Dispose()
        {
            try
            {
                // Keep the original Process and handle from Process.Start for its
                // entire lifetime. A different process cannot inherit our handle.
                if (StillBackground())
                {
                    _process.Kill();
                    Logger.Info("22E4 Pro stopped its own background CXT Hub.");
                }
            }
            catch (InvalidOperationException) { } // Already exited.
            catch (Exception ex) { Logger.Warn("22E4 Pro background Hub exit failed: " + ex.Message); }
            finally { _released = true; _process.Dispose(); }
        }
    }
}
