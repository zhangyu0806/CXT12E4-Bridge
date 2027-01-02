using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Cxt1024Bridge
{
    // Stock 22E4 Pro reports JS_0..22 on its own HID joystick collection.
    // No main-keyboard modifiers, global hook shortcuts or matrix polling for these keys.
    internal sealed class Pro22Input : IDisposable
    {
        [DllImport("hid.dll")]
        private static extern int HidP_GetUsages(int type, ushort page, ushort collection,
            [Out] ushort[] usages, ref uint count, IntPtr data, byte[] report, uint size);

        internal static volatile bool Attached;
        private readonly LayerManager _layers;
        private readonly ActionEngine _actions;
        private readonly LightingController _lighting;
        private readonly ManualResetEvent _quit = new ManualResetEvent(false);
        private readonly Thread _thread;
        private IntPtr _window;
        private long _generation;
        private int _layer;

        internal Pro22Input(LayerManager layers, ActionEngine actions, LightingController lighting)
        {
            _layers = layers;
            _actions = actions;
            _lighting = lighting;
            _thread = new Thread(Run) { IsBackground = true, Name = "CXT 22E4 buttons" };
            _thread.Start();
        }

        private void Run()
        {
            var clock = Stopwatch.StartNew();
            using (var recovery = new Pro22Recovery(Pro22Hub.Start, true))
            {
                do
                {
                    string path = null;
                    try
                    {
                        var devices = HidEnumerator.Enumerate();
                        var input = devices.SingleOrDefault(d => d.Is22Input);
                        var config = devices.SingleOrDefault(d => d.Is22Config);
                        var state = Pro22Status.Incompatible;
                        bool joystickK4 = false;
                        if (input != null && config != null)
                        {
                            path = config.Path;
                            lock (Pro22Layout.DeviceGate)
                            {
                                if (_quit.WaitOne(0)) return;
                                state = Pro22Layout.Probe(config, false, out joystickK4);
                            }
                        }
                        if (_quit.WaitOne(0)) return;
                        recovery.Observe(path, state, clock.ElapsedMilliseconds);
                        if (state == Pro22Status.Ready) Listen(input, joystickK4);
                    }
                    catch (Exception ex)
                    {
                        recovery.Observe(path, Pro22Status.Transient, clock.ElapsedMilliseconds);
                        if (!_quit.WaitOne(0)) Logger.Warn("22E4 Pro disconnected or unavailable: " + ex.Message);
                    }
                    finally
                    {
                        if (Attached)
                        {
                            Attached = false;
                            _lighting.SetNumeric(false);
                        }
                    }
                } while (!_quit.WaitOne(3000));
            }
        }

        private void Dispatch(string kind, int value)
        {
            if (kind == "num")
            {
                _lighting.SetNumeric(value == 1);
                Logger.Info("22E4 Pro mode: " + (value == 1 ? "numeric" : "work"));
            }
            else _actions.Pro22Action(kind, value, _layer, _window, _generation);
        }

        // Keep the encoder outside the NUM/FN and long-press state machine.
        // A button can appear in several reports while another key is held.
        internal static int Decode(ushort[] usages, uint count, bool joystickK4,
            ref int previousTurn, out EncoderGesture? turn)
        {
            int mask = 0;
            for (int i = 0; i < count; i++)
                if (usages[i] >= 1 && usages[i] <= 23) mask |= 1 << usages[i];
            const int ccw = 1 << Pro22Layout.K4CcwUsage, cw = 1 << Pro22Layout.K4CwUsage;
            int held = mask & (ccw | cw);
            turn = null;
            if (joystickK4 && (held & ~previousTurn) != 0)
            {
                if (held == ccw) turn = EncoderGesture.CounterClockwise;
                if (held == cw) turn = EncoderGesture.Clockwise;
            }
            previousTurn = held;
            return mask & ~(ccw | cw);
        }

        private void Accept(Pro22Keys keys, int mask, long now, EncoderGesture? turn = null)
        {
            IntPtr window = NativeMethods.GetForegroundWindow();
            long generation = _layers.ContextGeneration;
            int layer = _layers.CurrentLayer;
            if (_generation != generation || _window != window || _layer != layer)
                keys.Cancel();
            _generation = generation;
            _window = window;
            _layer = layer;
            try
            {
                keys.Update(mask, now, layer);
                if (turn.HasValue)
                    _actions.DeviceEncoder("pro22", layer, 4, turn.Value, window, generation);
            }
            catch (Exception ex) { keys.Cancel(); Logger.Error("22E4 Pro input failed", ex); }
        }

        private void Listen(HidDeviceInfo device, bool joystickK4)
        {
            using (SafeFileHandle handle = NativeMethods.CreateFile(device.Path, NativeMethods.GenericRead,
                NativeMethods.FileShareRead | NativeMethods.FileShareWrite, IntPtr.Zero,
                NativeMethods.OpenExisting, NativeMethods.FileFlagOverlapped, IntPtr.Zero))
            {
                IntPtr data;
                if (handle.IsInvalid || !NativeMethods.HidD_GetPreparsedData(handle, out data))
                    throw new IOException("22E4 Pro button descriptor unavailable.");
                try
                {
                    using (var stream = new FileStream(handle, FileAccess.Read, 12, true))
                    {
                        var keys = new Pro22Keys(Dispatch);
                        keys.WorkTap = delegate(int key)
                        {
                            string control = Pro22Keys.ControlId(key);
                            if (control == null) return;
                            var profiles = _actions.Profiles;
                            string action = profiles == null ? control : profiles.Action("pro22", control, _layer);
                            _actions.NamedAction(action, _layer, _window, _generation, WindowsControllerClock.Now, "pro22");
                        };
                        var report = new byte[12];
                        var usages = new ushort[32];
                        var clock = Stopwatch.StartNew();
                        int mask = 0, previousTurn = 0;
                        Attached = true;
                        Logger.Info(joystickK4 ? "22E4 Pro K4 input: JS_21/JS_22 (no Ctrl marker)." :
                            "22E4 Pro K4 input: legacy RightCtrl+F13/F15.");
                        Logger.Info(SessionSource.Dual ? "22E4 Pro USB input active. L1 Orca, L2 Codex. FN + * switches apps. Mode: work." :
                            SessionSource.Orca ? "22E4 Pro USB input active. Orca digits 1-9,0 = chats 01-10; left = bots 01-08. FN modifier only, FN + / = bot 08. Mode: work." :
                            "22E4 Pro USB input active. Nine Codex tasks, eight tmux sessions. Mode: work.");
                        while (!_quit.WaitOne(0))
                        {
                            IAsyncResult read = stream.BeginRead(report, 0, 12, null, null);
                            using (WaitHandle ready = read.AsyncWaitHandle)
                            {
                                WaitHandle[] waits = { ready, _quit };
                                while (true)
                                {
                                    int which = WaitHandle.WaitAny(waits, keys.Holding ? 8 : Timeout.Infinite);
                                    if (which == 0) break;
                                    if (which == 1)
                                    {
                                        NativeMethods.CancelIoEx(handle, IntPtr.Zero);
                                        try { stream.EndRead(read); } catch (IOException) { }
                                        return;
                                    }
                                    Accept(keys, mask, clock.ElapsedMilliseconds);
                                }
                                if (stream.EndRead(read) != 12 || report[0] != 8)
                                    throw new IOException("Unexpected 22E4 Pro button report.");
                            }
                            uint count = 32;
                            if (HidP_GetUsages(0, 9, 0, usages, ref count, data, report, 12) != 0x110000)
                                throw new IOException("Unable to decode 22E4 Pro buttons.");
                            EncoderGesture? turn;
                            mask = Decode(usages, count, joystickK4, ref previousTurn, out turn);
                            Accept(keys, mask, clock.ElapsedMilliseconds, turn);
                        }
                    }
                }
                finally { NativeMethods.HidD_FreePreparsedData(data); }
            }
        }

        public void Dispose()
        {
            _quit.Set();
            if (_thread.Join(2500)) _quit.Dispose();
        }
    }
}
