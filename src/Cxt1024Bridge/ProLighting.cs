using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Cxt1024Bridge
{
    // USB 12E4 Pro and 22E4 Pro, stock protocol 3. Never send legacy VIA/QMK lighting commands.
    // A named, globally selected slot is the user's opt-in. The Hub owns its
    // binding and brightness. Only the LED colors belong to the Bridge.
    internal sealed class ProLighting
    {
        internal const byte Slot = 7;
        private const int ChunkSize = 24;
        private const int ColorOffset = 17;
        private static readonly byte[] Name = Encoding.ASCII.GetBytes("CXT Bridge".PadRight(16, '\0'));
        private static readonly byte[] Name22 = Encoding.ASCII.GetBytes("CXT 22E4 Bridge".PadRight(16, '\0'));
        private readonly bool _is22;
        private readonly Func<byte[], byte[]> _exchange;

        internal ProLighting(Func<byte[], byte[]> exchange, bool is22 = false)
        {
            _is22 = is22;
            _exchange = exchange;
        }

        internal static byte[] Colors(AiTaskState[] tasks, bool[] present, AiTaskState[] terminals, bool[] online)
        {
            var colors = new byte[36];
            for (int key = 1; key <= 12; key++)
            {
                int slot = ActionEngine.TaskSlotForKey(key) - 1;
                bool task = slot >= 0;
                if (!task) slot = ActionEngine.TerminalSessionSlotForKey(key) - 1;
                if (!(task ? present[slot] : online[slot])) continue;
                // Each four-key row is wired right to left, including the middle row.
                int pos = 3 * ((key - 1) ^ 3);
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

        internal static byte[] Colors22(AiTaskState[] tasks, bool[] present, AiTaskState[] terminals, bool[] online, bool numeric)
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
                int digit = key <= 21 ? Pro22Keys.Digit[key] : -1;
                if (session > 0)
                {
                    if (online[session-1]) SetColor(colors, pos, terminals[session-1]);
                }
                else if (digit > 0)
                {
                    if (present[digit-1]) SetColor(colors, pos, tasks[digit-1]);
                }
                else SetColor(colors, pos, AiTaskState.Idle); // *, /, 0 and Enter match the idle keys.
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

        private byte[] ReadSlot()
        {
            var data = new byte[96];
            for (byte offset = 0; offset < data.Length; offset += ChunkSize)
            {
                byte[] reply = Request(0x1F, 0x26, Slot, offset);
                CheckChunk(reply, offset);
                Buffer.BlockCopy(reply, 5, data, offset, ChunkSize);
            }
            return data;
        }

        private static void CheckChunk(byte[] reply, int offset)
        {
            if (reply[2] != Slot || reply[3] != offset || reply[4] != 0)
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
            Array.Clear(data, 89, 7); // Firmware supplies checksum and revision on commit.
            for (byte offset = 0; offset < data.Length; offset += ChunkSize)
            {
                var packet = new byte[4 + ChunkSize];
                packet[0] = 0x1F;
                packet[1] = 0x27;
                packet[2] = Slot;
                packet[3] = offset;
                Buffer.BlockCopy(data, offset, packet, 4, ChunkSize);
                CheckChunk(Request(packet), offset);
            }
            if (!ReadSlot().Take(89).SequenceEqual(data.Take(89)))
                throw new IOException("12E4 Pro lighting readback mismatch.");
            changed = true;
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

        internal void Update(HidDeviceInfo device, long now, byte[] colors, bool idle)
        {
            _model = device.Is22Config ? "22E4 Pro" : "12E4 Pro";
            if (now < _nextAttempt || (now < _nextCheck && _confirmed != null &&
                idle == _preview && (idle || colors.SequenceEqual(_confirmed)))) return;

            _nextAttempt = now + 5000; // also back off on a timeout or rejected write
            Process[] hubs = Process.GetProcessesByName("CXT Hub");
            foreach (var hub in hubs) hub.Dispose();
            if (hubs.Length > 0)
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
            bool changed;
            bool writing = false;
            using (var session = new HidSession(device))
            {
                var protocol = new ProLighting(delegate(byte[] packet)
                {
                    if (!writing && packet[0] == 0x1F && packet[1] == 0x27)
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
                if (!protocol.Sync(colors, idle, _preview || _confirmed == null, out changed))
                {
                    Report(device.Is22Config ? "inactive: select static preset 7 named CXT 22E4 Bridge on stock v2.0.3" : "inactive: select static preset 7 named CXT Bridge on stock v3.0.3");
                    _confirmed = null;
                    return;
                }
            }
            if (!idle) _failures = 0;
            _confirmed = colors;
            _preview = idle;
            _nextAttempt = now + 500;
            _nextCheck = now + 15000;
            Report(idle ? "idle preview" : "Codex and tmux status lights active");
            if (changed) Logger.Info(_model + " LED colors updated and verified.");
        }

        private void Report(string status)
        {
            if (_status != status) Logger.Info(_model + ": " + status + ".");
            _status = status;
        }
    }
}
