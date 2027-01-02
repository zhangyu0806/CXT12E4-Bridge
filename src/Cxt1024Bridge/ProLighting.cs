using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Cxt1024Bridge
{
    // USB Pro, stock protocol 3. The ordinary 12E4 lighting protocol never runs here.
    // A named, globally selected slot is the user's opt-in. The Hub owns its
    // binding and brightness. Only the LED colors belong to the Bridge.
    internal sealed class ProLighting
    {
        internal const byte Slot = 7;
        private const int ChunkSize = 24;
        private const int ColorOffset = 17;
        private const byte SelectedTabHue = 128; // Cyan in the Pro's 8-bit HSV format.
        private static readonly byte[] Name = Encoding.ASCII.GetBytes("CXT Bridge".PadRight(16, '\0'));
        private static readonly byte[] Name22 = Encoding.ASCII.GetBytes("CXT 22E4 Bridge".PadRight(16, '\0'));
        private readonly bool _is22;
        private readonly Func<byte[], byte[]> _exchange;

        internal ProLighting(Func<byte[], byte[]> exchange, bool is22 = false)
        {
            _is22 = is22;
            _exchange = exchange;
        }

        internal static byte[] Colors(AiTaskState[] tasks, bool[] present, AiTaskState[] terminals, bool[] online,
            int layer = 1)
        {
            var colors = new byte[36];
            for (int key = 1; key <= 12; key++)
            {
                // Each four-key row is wired right to left, including the middle row.
                int pos = 3 * ((key - 1) ^ 3);
                if (SessionSource.Dual && layer == 2)
                {
                    // Codex uses keys 1–3 and 5–7 on this layout.
                    int index = ActionEngine.TaskSlotForKey(key) - 1;
                    SetColor(colors, pos, index >= 0 && present[index] ? tasks[index] : AiTaskState.Idle);
                    continue;
                }
                bool task = SessionSource.Orca ? !WindowsLayerProfiles.Pro12IsBot(key) : ActionEngine.TaskSlotForKey(key) > 0;
                int slot = (SessionSource.Orca ? WindowsLayerProfiles.Pro12Number(key) :
                    task ? ActionEngine.TaskSlotForKey(key) : ActionEngine.TerminalSessionSlotForKey(key)) - 1;
                if (!(task ? present[slot] : online[slot]))
                {
                    if (SessionSource.Orca) SetColor(colors, pos, AiTaskState.Idle);
                    continue;
                }
                AiTaskState state = task ? tasks[slot] : terminals[slot];
                SetColor(colors, pos, state);
            }
            return colors;
        }

        internal static int Led22(int key)
        {
            if (key < 1 || key > 22) throw new ArgumentOutOfRangeException("key");
            return key > 20 ? 42 - key : ((key - 1) / 5) * 5 + 4 - (key - 1) % 5;
        }

        internal static byte[] Colors22(AiTaskState[] tasks, bool[] present, AiTaskState[] terminals, bool[] online,
            bool numeric, int[] tabs = null)
        {
            var colors = new byte[66];
            for (int key = 1; key <= 22; key++)
            {
                int pos = 3 * Led22(key);
                if (key == Pro22Keys.Num)
                {
                    if (numeric) { colors[pos] = 200; colors[pos+1] = 255; }
                    colors[pos+2] = 255; // White in work mode, purple in numeric mode.
                    continue;
                }
                int session = key <= 21 ? Pro22Keys.Session[key] : 0;
                int digit = key <= 21 ? Pro22Keys.DigitSlot(key) : -1;
                if (digit > 0 && tabs != null && SessionSource.Orca && !SessionSource.Dual)
                {
                    int tab = tabs[digit - 1];
                    if (tab == 1) SetColor(colors, pos, AiTaskState.Idle);
                    else if (tab == 2)
                    {
                        colors[pos] = SelectedTabHue;
                        colors[pos + 1] = colors[pos + 2] = 255;
                    }
                    continue; // Missing positions stay dark even when the global chat is busy.
                }
                if (session > 0 && online[session-1]) SetColor(colors, pos, terminals[session-1]);
                // Physical zero is slot 10 in Orca, but Codex has only nine task slots.
                else if (digit > 0 && digit <= present.Length && present[digit-1]) SetColor(colors, pos, tasks[digit-1]);
                // White backlight does not make an empty slot actionable.
                else if (SessionSource.Orca || (session == 0 && digit <= 0)) SetColor(colors, pos, AiTaskState.Idle);
            }
            return colors;
        }

        private static void SetColor(byte[] colors, int pos, AiTaskState state)
        {
            switch (state)
            {
                case AiTaskState.Idle: break;
                case AiTaskState.Thinking: colors[pos] = 170; break;
                case AiTaskState.Completed: colors[pos] = 85; break;
                case AiTaskState.WaitingForInput: colors[pos] = 30; break;
                case AiTaskState.Error: break;
                default: return;
            }
            colors[pos + 1] = state == AiTaskState.Idle ? (byte)0 : (byte)255;
            colors[pos + 2] = 255;
        }

        private byte[] Request(params byte[] data)
        {
            var packet = new byte[32];
            Buffer.BlockCopy(data, 0, packet, 0, data.Length);
            byte[] reply = _exchange(packet);
            if (reply == null || reply.Length != 32 || reply[0] != data[0] ||
                (data[0] == 0x1F && reply[1] != data[1]))
                throw new IOException("Unexpected Pro lighting response.");
            return reply;
        }

        private bool Selected()
        {
            byte[] version = Request(0x16);
            if (version[1] != 3 || version[2] != (_is22 ? 2 : 3) || version[3] != 0 || version[4] != 3) return false;
            byte[] caps = Request(0x1F, 0x25);
            if (caps[2] != 3 || caps[3] != 8 || caps[4] != 96 || caps[5] != 16 ||
                caps[7] != 51 || caps[10] != (_is22 ? 22 : 12)) return false;
            byte[] global = Request(0x1F, 0x1C, 0xFF);
            return global[2] == 3 && global[3] == 0xFF && global[6] == caps[7] + Slot &&
                global[10] == 1 && global[11] == Slot;
        }

        private byte[] ReadSlot(byte slot = Slot)
        {
            var data = new byte[96];
            for (byte offset = 0; offset < data.Length; offset += ChunkSize)
            {
                byte[] reply = Request(0x1F, 0x26, slot, offset);
                CheckChunk(reply, slot, offset);
                Buffer.BlockCopy(reply, 5, data, offset, ChunkSize);
            }
            return data;
        }

        private static void CheckChunk(byte[] reply, byte slot, int offset)
        {
            if (reply[2] != slot || reply[3] != offset || reply[4] != 0)
                throw new IOException("Pro did not confirm the lighting chunk.");
        }

        // false means the firmware or profile is not opted in. No writes in that case.
        internal bool Sync(byte[] colors, bool idle, bool clearPreview, out bool changed)
        {
            changed = false;
            if (colors == null || colors.Length != (_is22 ? 66 : 36)) throw new ArgumentException("Incorrect number of HSV triples.");
            if (!Selected()) return false;
            byte[] data = ReadSlot();
            if (data[16] != 1 || !(_is22 ? Name22 : Name).SequenceEqual(data.Take(16)) || data[83] != 0 || data[88] == 0)
                return false;

            // A temporary preview is safe for sleep. Never persist a blank idle effect.
            if (idle)
            {
                if (Request(0x1F, 0x1E, 0, 1, 127, 0, 0)[2] != 0)
                    throw new IOException("Pro idle lighting preview rejected.");
                return true;
            }
            if (clearPreview && Request(0x1F, 0x1F)[2] != 0)
                throw new IOException("Pro lighting preview did not clear.");

            // A preset save is persistent. Compare against the device itself on
            // every update, including reconnects, retries, and process restarts.
            if (colors.SequenceEqual(data.Skip(ColorOffset).Take(colors.Length))) return true;
            Buffer.BlockCopy(colors, 0, data, ColorOffset, colors.Length);
            WriteSlot(Slot, data);
            changed = true;
            return true;
        }

        private void WriteSlot(byte slot, byte[] data)
        {
            Array.Clear(data, 89, 7); // Firmware supplies checksum and revision on commit.
            for (byte offset = 0; offset < data.Length; offset += ChunkSize)
            {
                var packet = new byte[4 + ChunkSize];
                packet[0] = 0x1F;
                packet[1] = 0x27;
                packet[2] = slot;
                packet[3] = offset;
                Buffer.BlockCopy(data, offset, packet, 4, ChunkSize);
                CheckChunk(Request(packet), slot, offset);
            }
            if (!ReadSlot(slot).Take(89).SequenceEqual(data.Take(89)))
                throw new IOException("Pro lighting readback mismatch in slot " + slot);
        }

        // Reserved separately, only on a 22E4 with explicit opt-in. The active
        // effect is volatile. The global binding always remains on slot 7.
        private const byte PulseSlot = 6, BaseEffect = 51 + Slot, PulseEffect = 51 + PulseSlot;
        private static readonly byte[] PulseName = Encoding.ASCII.GetBytes("CXT 22E4 Pulse".PadRight(16, '\0'));

        private int ActiveEffect()
        {
            byte[] r = Request(8, 3, 2);
            if (r[1] != 3 || r[2] != 2) throw new IOException("Cannot read the 22E4 active effect.");
            return r[3];
        }

        private void SelectTemporaryEffect(byte effect)
        {
            // RGB matrix channel 3, effect 2. Never send a lighting save (9).
            byte[] r = Request(7, 3, 2, effect);
            if (r[1] != 3 || r[2] != 2 || ActiveEffect() != effect)
                throw new IOException("22E4 temporary effect was not confirmed.");
        }

        internal bool Pulse22(int layer, byte[] colors, Func<int, bool> interrupted)
        {
            if (!_is22 || layer < 0 || layer > 7 || colors == null || colors.Length != 66 || !Selected())
                return false;
            byte[] normal = ReadSlot(), pulse = ReadSlot(PulseSlot);
            if (!Name22.SequenceEqual(normal.Take(16)) || normal[16] != 1 || normal[83] != 0 || normal[88] == 0 ||
                !PulseName.SequenceEqual(pulse.Take(16)) || pulse[16] != 1 || pulse[83] != 0 || pulse[88] == 0 ||
                !colors.SequenceEqual(normal.Skip(ColorOffset).Take(66))) return false;
            int active = ActiveEffect();
            if (active == PulseEffect) SelectTemporaryEffect(BaseEffect); // recover after an interrupted pulse
            else if (active != BaseEffect) return false;

            LayerDefinition definition = BridgeDefinitions.GetLayer(layer);
            int key = Array.IndexOf(Pro22Keys.Digit, definition.IndicatorKey);
            int pos = ColorOffset + 3 * Led22(key);
            byte[] target = (byte[])normal.Clone();
            PulseName.CopyTo(target, 0);
            // Keep a selected second tab cyan through both L2 flashes.
            if (!(SessionSource.Orca && !SessionSource.Dual && layer == 2 && normal[pos] == SelectedTabHue && normal[pos + 1] == 255))
            {
                BridgeDefinitions.RgbToQmkHsv(definition.Red, definition.Green, definition.Blue,
                    out target[pos], out target[pos + 1]);
                target[pos + 2] = Math.Max(definition.Red, Math.Max(definition.Green, definition.Blue));
            }
            // If the hue already matches (including L7 and unread green), pulse the value.
            if (target[pos] == normal[pos] && target[pos + 1] == normal[pos + 1] &&
                target[pos + 2] == normal[pos + 2]) target[pos + 2] = 112;
            if (!target.Take(89).SequenceEqual(pulse.Take(89))) WriteSlot(PulseSlot, target);
            // Match the original layer indicator's 0..220 and 340..560 ms windows.
            for (int flash = 0; flash < 2; flash++)
            {
                if (flash > 0 && interrupted(120)) break;
                try
                {
                    SelectTemporaryEffect(PulseEffect);
                    if (interrupted(220)) break;
                }
                finally
                {
                    try { SelectTemporaryEffect(BaseEffect); }
                    catch (IOException) { SelectTemporaryEffect(BaseEffect); }
                }
            }
            return true;
        }
    }

    // Runs only on the existing lighting worker. No HID, disk or process work on the input thread.
    internal sealed class ProLightingWorker
    {
        private byte[] _confirmed;
        private byte[] _lastAttempt;
        private int _failures;
        private bool _preview;
        private long _nextAttempt = 1200; // coalesce startup notifications
        private long _nextCheck;
        private string _status;
        private string _model;

        private int _stableLayer = -1, _reportedLayer = -1, _pulseFailures;
        private long _nextPulse, _pulseBackoff;

        internal int WaitMilliseconds(long now)
        {
            long remaining = _nextPulse - now;
            return remaining > 0 && remaining < 500 ? (int)remaining : 500;
        }

        internal void Update(HidDeviceInfo device, long now, byte[] colors, bool idle, int layer, Func<int, bool> interrupted)
        {
            _model = device.Is22Config ? "22E4 Pro" : "12E4 Pro";
            int requested = device.Is22Config && Pro22Input.Attached && !idle ? layer : -1;
            if (requested != _stableLayer)
            {
                _stableLayer = requested;
                // Coalesce transient focus changes, including the screenshot overlay.
                _nextPulse = requested < 0 ? 0 : now + 700;
            }
            bool pulseDue = requested >= 0 && now >= _nextPulse && now >= _pulseBackoff && _pulseFailures < 2;
            bool syncDue = now >= _nextCheck || _confirmed == null || idle != _preview ||
                (!idle && !colors.SequenceEqual(_confirmed));
            if (now < _nextAttempt || (!syncDue && !pulseDue)) return;

            _nextAttempt = now + 5000; // also back off on a timeout or rejected write
            if (Pro22Hub.Running())
            {
                Report("paused while CXT Hub is running");
                _confirmed = _lastAttempt = null;
                _failures = 0;
                _nextAttempt = now + 2000;
                return;
            }
            // One retry allows recovery from an interrupted transfer. Keep probing
            // the device but never repeatedly save a rejected frame.
            if (_lastAttempt == null || !colors.SequenceEqual(_lastAttempt)) _failures = 0;
            bool changed = false;
            bool writing = false;
            using (var session = new HidSession(device))
            {
                var protocol = new ProLighting(delegate(byte[] packet)
                {
                    if (!writing && packet[0] == 0x1F && packet[1] == 0x27 && packet[2] == ProLighting.Slot)
                    {
                        if (_failures >= 2)
                        {
                            _nextAttempt = now + 30000;
                            throw new IOException("Pro preset verification failed twice; check CXT Hub.");
                        }
                        writing = true;
                        _lastAttempt = colors;
                        _failures++;
                    }
                    return session.ExchangeRaw(packet, 450);
                }, device.Is22Config);
                if (syncDue && !protocol.Sync(colors, idle, _preview || _confirmed == null, out changed))
                {
                    Report(device.Is22Config ? "inactive: select static preset 7 named CXT 22E4 Bridge on stock v2.0.3" : "inactive: select static preset 7 named CXT Bridge on stock v3.0.3");
                    _confirmed = null;
                    return;
                }
                if (pulseDue)
                {
                    _nextPulse = now + 1500;
                    try
                    {
                        // Only the lighting worker waits. No HID or timer work on the input path.
                        if (protocol.Pulse22(layer, colors, interrupted))
                        {
                            _pulseFailures = 0;
                            if (_reportedLayer != layer)
                                Logger.Info("22E4 Pro layer pulse verified: L" + BridgeDefinitions.GetLayer(layer).Number +
                                    " " + BridgeDefinitions.GetLayer(layer).HexColor);
                            _reportedLayer = layer;
                        }
                        else
                        {
                            _reportedLayer = -1;
                            _pulseBackoff = now + 30000;
                            _nextCheck = 0;
                        }
                    }
                    catch (Exception ex)
                    {
                        _pulseFailures++;
                        _pulseBackoff = now + 30000;
                        _reportedLayer = -1;
                        Logger.Error("22E4 Pro pulse suspended, retaining status lights", ex);
                    }
                }
            }
            if (!idle) _failures = 0;
            _confirmed = colors;
            _preview = idle;
            _nextAttempt = now + 500;
            if (syncDue) _nextCheck = now + 15000;
            Report(idle ? "idle preview" : !SessionSource.Orca ? "Codex and tmux status lights active" :
                SessionSource.Dual && layer == 2 ? (device.Is22Config ? "9 Codex tasks / 8 Orca bots" : "6 Codex tasks") :
                device.Is22Config && layer == 2 ? "Orca tab lights active: 8 bots / 10 tab positions" :
                device.Is22Config ? "Orca status lights active: 8 bots / 10 chats" : "Orca status lights active: 6 bots / 6 chats");
            if (changed) Logger.Info(_model + " LED colors updated and verified.");
        }

        private void Report(string status)
        {
            if (_status != status) Logger.Info(_model + ": " + status + ".");
            _status = status;
        }
    }
}
