using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Cxt1024Bridge
{
    internal enum AiTaskState
    {
        Idle,
        Thinking,
        Completed,
        WaitingForInput,
        Error
    }

    internal sealed class LightingController : IDisposable
    {
        // The 22E4's per-key presets persist across power cycles. Sample on the
        // lighting worker and skip intermediate selections during a fast turn.
        internal sealed class TabLightSampler
        {
            private long _nextRead;
            private int[] _last, _stable;

            internal int[] Sample(int layer, bool active, long now, Func<int[]> read)
            {
                if (!SessionSource.Orca || SessionSource.Dual || layer != 2 || !active)
                {
                    _last = _stable = null;
                    _nextRead = 0;
                    return null;
                }
                if (now < _nextRead) return _stable;
                _nextRead = now + 500;
                int[] tabs;
                try { tabs = read(); }
                catch (Exception) { tabs = null; } // Transient UIA errors are not HID failures.
                if (tabs == null || tabs.Length != OrcaSlots.DigitCount) tabs = new int[OrcaSlots.DigitCount];
                if (_stable == null || _last.SequenceEqual(tabs)) _stable = tabs;
                _last = tabs;
                return _stable;
            }
        }

        internal const uint IdleLightsOffMilliseconds = 40u * 60u * 1000u;
        private readonly object _gate = new object();
        private readonly AutoResetEvent _changed = new AutoResetEvent(false);
        private readonly Thread _worker;
        private int _layer;
        private bool _stopping;
        // Each provider publishes a fresh immutable snapshot. Changing layers
        // selects a bank without waiting for either monitor to poll again.
        internal sealed class TaskBank
        {
            internal readonly AiTaskState[] States;
            internal readonly bool[] Present;
            internal readonly string[] ThreadIds;

            internal TaskBank(int count)
            {
                States = new AiTaskState[count];
                Present = new bool[count];
                ThreadIds = new string[count];
            }
        }

        internal sealed class TaskBanks
        {
            internal TaskBank Codex = new TaskBank(9);
            internal TaskBank Chats = new TaskBank(OrcaSlots.DigitCount);

            internal TaskBank ForLayer(int layer)
            {
                return SessionSource.Orca && !SessionSource.IsCodex(layer) ? Chats : Codex;
            }

            // The Passport mirror must never pair Orca statuses with Codex IDs.
            internal TaskBank Passport { get { return SessionSource.CodexEnabled ? Codex : Chats; } }

            internal void SetCodex(IList<ChatGptTaskStatusSlot> slots)
            {
                var bank = new TaskBank(9);
                if (slots != null)
                    foreach (var task in slots)
                    {
                        int index = task.Slot - 1;
                        if (index < 0 || index >= bank.States.Length) continue;
                        bank.States[index] = task.State;
                        bank.Present[index] = true;
                        bank.ThreadIds[index] = task.ThreadId;
                    }
                Codex = bank;
            }

            internal void SetOrca(IList<TerminalSessionStatusSlot> slots, AiTaskState[] bots, bool[] online)
            {
                var bank = new TaskBank(OrcaSlots.DigitCount);
                MapOrca(slots, bank.States, bank.Present, bots, online);
                Chats = bank;
            }
        }

        private readonly TaskBanks _banks = new TaskBanks();
        private readonly AiTaskState[] _terminalStates = new AiTaskState[8];
        private readonly bool[] _terminalPresent = new bool[8];
        private volatile bool _numeric;
        internal void SetNumeric(bool enabled)
        {
            _numeric = enabled;
            _changed.Set();
        }
        private bool _tasksSampled;
        private bool _terminalsSampled;
        private bool _factoryFirmwareLogged;
        private bool _customFirmwareLogged;
        private bool _idleLightsOff;
        private readonly Timer _healthTimer;
        private volatile string _phase = "waiting";
        private int _phaseAt;
        private int _slowReported;

        internal LightingController()
        {
            _healthTimer = new Timer(delegate
            {
                string phase = _phase;
                if (phase != "waiting" && unchecked((uint)(Environment.TickCount - Volatile.Read(ref _phaseAt))) >= 2500u &&
                    Interlocked.Exchange(ref _slowReported, 1) == 0)
                    Logger.Warn("Lighting worker delayed >2500ms; phase=" + phase);
            }, null, 1000, 1000);
            _worker = new Thread(WorkerLoop);
            _worker.Name = "CXT 12E4 RGB controller";
            _worker.IsBackground = true;
            _worker.Start();
        }

        internal void SetLayer(int layer)
        {
            lock (_gate)
            {
                _layer = layer;
            }
            _changed.Set();
        }

        internal void SetTaskStates(IList<ChatGptTaskStatusSlot> slots)
        {
            lock (_gate)
            {
                _tasksSampled = true;
                _banks.SetCodex(slots);
            }
            _changed.Set();
        }

        internal void SetTerminalStates(IList<TerminalSessionStatusSlot> slots)
        {
            lock (_gate)
            {
                if (SessionSource.Orca)
                {
                    _banks.SetOrca(slots, _terminalStates, _terminalPresent);
                    _terminalsSampled = true;
                    _changed.Set();
                    return;
                }
                _terminalsSampled = true;
                for (int i = 0; i < _terminalStates.Length; i++)
                {
                    _terminalStates[i] = AiTaskState.Idle;
                    _terminalPresent[i] = false;
                }
                if (slots != null)
                {
                    for (int i = 0; i < slots.Count; i++)
                    {
                        int index = slots[i].Slot - 1;
                        if (index >= 0 && index < _terminalStates.Length)
                        {
                            _terminalStates[index] = slots[i].State;
                            _terminalPresent[index] = slots[i].Present;
                        }
                    }
                }
            }
            _changed.Set();
        }

        internal static void MapOrca(IList<TerminalSessionStatusSlot> slots,
            AiTaskState[] tasks, bool[] present, AiTaskState[] left, bool[] online)
        {
            Array.Clear(tasks, 0, tasks.Length); Array.Clear(present, 0, present.Length);
            Array.Clear(left, 0, left.Length); Array.Clear(online, 0, online.Length);
            if (slots == null) return;
            foreach (var chat in slots)
            {
                int i = chat.Slot - 1;
                if (!chat.Present || i < 0) continue;
                if (i < tasks.Length) { tasks[i] = chat.State; present[i] = true; }
                int j = chat.Slot - OrcaSlots.FirstBot;
                if (j >= 0 && j < left.Length) { left[j] = chat.State; online[j] = true; }
            }
        }

        private bool InterruptPulse(int milliseconds)
        {
            if (!_changed.WaitOne(milliseconds)) return false;
            _changed.Set(); // let the worker process the new foreground or status without waiting
            return true;
        }

        private void WorkerLoop()
        {
            using (var recovery = new Pro22Recovery(Pro22Hub.Start12, true, "12E4 Pro"))
                RunLighting(recovery);
        }

        private void RunLighting(Pro22Recovery recovery)
        {
            HidDeviceInfo cachedDevice = null;
            long lastSuccess = 0;
            var clock = Stopwatch.StartNew();
            var pro = new ProLightingWorker();
            var tabLights = new TabLightSampler();
            long retryAfter = 0;
            while (true)
            {
                _changed.WaitOne(pro.WaitMilliseconds(clock.ElapsedMilliseconds));
                if (_stopping)
                    break;

                int layer;
                bool sampled;
                TaskBank tasks, chats, passport;
                var terminalStates = new AiTaskState[8];
                var terminalPresent = new bool[8];
                lock (_gate)
                {
                    layer = _layer;
                    tasks = _banks.ForLayer(layer);
                    chats = _banks.Chats;
                    passport = _banks.Passport;
                    sampled = _terminalsSampled && (tasks == chats || _tasksSampled);
                    Array.Copy(_terminalStates, terminalStates, terminalStates.Length);
                    Array.Copy(_terminalPresent, terminalPresent, terminalPresent.Length);
                }

                try
                {
                    // Preserve the existing Passport mirror, off the HID path.
                    PassportStatusExport.Write(passport.States.Take(6).ToArray(), passport.Present.Take(6).ToArray(),
                        terminalStates.Take(6).ToArray(), terminalPresent.Take(6).ToArray(), passport.ThreadIds.Take(6).ToArray());
                    long cycleStarted = clock.ElapsedMilliseconds;
                    if (cycleStarted < retryAfter) continue;
                    bool idle = ShouldSuspendLightingForIdle();
                    Volatile.Write(ref _phaseAt, Environment.TickCount);
                    _phase = cachedDevice == null ? "device-discovery" : "hid-exchange";
                    HidDeviceInfo device;
                    try { device = cachedDevice ?? HidEnumerator.FindLightingDevice(); }
                    catch { recovery.Observe(null, Pro22Status.Incompatible, cycleStarted); throw; }
                    if (device == null || !device.IsCxt12E4Pro)
                        recovery.Observe(null, Pro22Status.Incompatible, cycleStarted);
                    if (device == null)
                    {
                        retryAfter = cycleStarted + 3000;
                        continue;
                    }
                    if (SessionSource.Orca && device.IsCxt1024Raw)
                    {
                        // The original QMK 12E4's other six keys retain their
                        // Orca long-press hints even when L2 shows Codex tasks.
                        terminalStates = chats.States;
                        terminalPresent = chats.Present;
                    }
                    if (device.IsCxt12E4Pro || device.Is22Config)
                    {
                        // Avoid persisting an empty startup frame while the first WSL poll is in flight.
                        // A missing WSL installation must not block Codex indefinitely.
                        if (!sampled && cycleStarted < 6000) continue;
                        if (device.Is22Config)
                        {
                            // UI Automation can wait on the renderer. Never hold
                            // either the HID or input state lock during a scan.
                            _phase = "tab-lights";
                            int[] tabs = tabLights.Sample(layer, !idle && Pro22Input.Attached,
                                cycleStarted, OrcaDesktop.ReadTabLights);
                            lock (_gate) if (_layer != layer || _stopping) continue;
                            _phase = "hid-exchange";
                            lock (Pro22Layout.DeviceGate)
                            {
                                if (!Pro22Input.Attached)
                                {
                                    // The button worker owns initialization. Discard cached
                                    // paths, failed pulse counters and stale LED readbacks.
                                    cachedDevice = null;
                                    pro = new ProLightingWorker();
                                    retryAfter = cycleStarted + 1500;
                                    continue;
                                }
                                pro.Update(device, cycleStarted, ProLighting.Colors22(tasks.States, tasks.Present,
                                    terminalStates, terminalPresent, _numeric, tabs), idle, layer, InterruptPulse);
                            }
                        }
                        else
                        {
                            if (cachedDevice == null && !Pro12Layout.Initialize(device, recovery, cycleStarted))
                            {
                                retryAfter = cycleStarted + 3000;
                                continue;
                            }
                            pro.Update(device, cycleStarted, ProLighting.Colors(tasks.States, tasks.Present,
                                terminalStates, terminalPresent, layer), idle, layer, InterruptPulse);
                        }
                        cachedDevice = device;
                        lastSuccess = 0;
                        continue;
                    }
                    if (idle)
                    {
                        lastSuccess = 0;
                        if (!_idleLightsOff)
                        {
                            Logger.Info("Windows input has been idle for 40 minutes; pausing the lighting heartbeat so all CXT 12E4 LEDs turn off.");
                            _idleLightsOff = true;
                        }
                        continue;
                    }
                    if (_idleLightsOff)
                    {
                        Logger.Info("Windows input resumed; restoring live CXT 12E4 task and " + SessionSource.Name + " lighting.");
                        _idleLightsOff = false;
                    }

                    if (!Cxt12E4LightingProtocol.IsCustomFirmware(device))
                    {
                        if (!_factoryFirmwareLogged)
                        {
                            Logger.Info("CXT 12E4 factory firmware detected; all host RGB writes remain disabled.");
                            _factoryFirmwareLogged = true;
                        }
                        continue;
                    }
                    _phase = "hid-exchange";
                    using (var lighting = new Cxt12E4LightingProtocol(device))
                        lighting.SetState(
                            layer,
                            tasks.States.Take(6).ToArray(),
                            tasks.Present.Take(6).ToArray(),
                            terminalStates.Take(6).ToArray(),
                            terminalPresent.Take(6).ToArray(),
                            false);
                    cachedDevice = device; // Avoid SetupAPI enumeration on every heartbeat.
                    long now = clock.ElapsedMilliseconds;
                    if (lastSuccess != 0 && now - lastSuccess >= 2500)
                        Logger.Warn("Lighting heartbeat recovered after gap_ms=" + (now - lastSuccess));
                    if (now - cycleStarted >= 1000)
                        Logger.Warn("Slow lighting HID cycle_ms=" + (now - cycleStarted));
                    lastSuccess = now;
                    if (!_customFirmwareLogged)
                    {
                        Logger.Info("CXT 12E4 per-key task-light firmware detected; ChatGPT and terminal RGB banks active.");
                        _customFirmwareLogged = true;
                    }
                }
                catch (Exception ex)
                {
                    if (cachedDevice == null || cachedDevice.IsCxt12E4Pro || cachedDevice.Is22Config)
                        retryAfter = clock.ElapsedMilliseconds + 3000;
                    cachedDevice = null; // Re-enumerate after unplug / reconnect / failed exchange.
                    Logger.Error("Unable to update CXT 12E4 per-key lighting", ex);
                }
                finally { _phase = "waiting"; Interlocked.Exchange(ref _slowReported, 0); }
            }
        }

        private static bool ShouldSuspendLightingForIdle()
        {
            var info = new NativeMethods.LastInputInfo();
            info.Size = (uint)Marshal.SizeOf(typeof(NativeMethods.LastInputInfo));
            if (!NativeMethods.GetLastInputInfo(ref info))
                return false;

            uint currentTick = unchecked((uint)Environment.TickCount);
            return HasReachedIdleLightsOff(currentTick, info.Time);
        }

        internal static bool HasReachedIdleLightsOff(uint currentTick, uint lastInputTick)
        {
            uint elapsed = unchecked(currentTick - lastInputTick);
            // Unsigned subtraction handles the normal 49.7-day tick wrap. A
            // result in the upper half of the range instead means Windows
            // reported a last-input tick slightly ahead of the current tick;
            // fail open and keep the lights active in that anomalous case.
            return elapsed < 0x80000000u && elapsed >= IdleLightsOffMilliseconds;
        }

        public void Dispose()
        {
            _stopping = true;
            _healthTimer.Dispose();
            _changed.Set();
            if (!_worker.Join(1500))
            {
                // The HID exchange may still be blocked.  Do not dispose the
                // wait handle underneath the live worker: after the exchange
                // returns it loops through WaitOne once more before observing
                // the stopping flag.
                Logger.Warn("RGB controller did not stop within 1500ms; leaving its wait handle alive until process exit.");
                return;
            }
            _changed.Dispose();
        }
    }
}
