using System;
using System.Collections.Generic;
using System.Linq;

namespace Cxt1024Bridge
{
    internal enum Pro22Status { Incompatible, Transient, HubRequired, Ready }

    internal static class Pro22Layout
    {
        // Serialize whole configuration sessions with the lighting worker.
        internal static readonly object DeviceGate = new object();

        // VIA 5 x 10 x 8. Do not replace vendor encoder markers in column 5.
        internal static Dictionary<int, int> Bindings()
        {
            var keys = new Dictionary<int, int>();
            for (int i = 0; i < 21; i++)
                keys[i < 20 ? (i / 5) * 10 + i % 5 : 43] = 0x7400 + i;
            for (int layer = 0; layer < 8; layer++) keys[layer * 50 + 44] = 0x28;
            int[] cw = { 21, 24, 18, 15 }, ccw = { 19, 22, 16, 13 }, press = { 14, 17, 20, 23 };
            int[] push = { 15, 40, 41, 42 };
            for (int i = 0; i < 4; i++)
            {
                keys[i * 10 + 6] = 0x1168 + cw[i] - 13;
                keys[i * 10 + 7] = 0x1168 + ccw[i] - 13;
                keys[push[i]] = 0x1168 + press[i] - 13;
            }
            return keys;
        }

        internal static bool Supported(byte[] fw)
        {
            return fw != null && fw.Length == 32 && fw[0] == 0x16 && fw[1] == 3 &&
                fw[2] == 2 && fw[3] == 0 && fw[4] == 3 && fw[18] == 8;
        }

        internal static Pro22Status Capabilities(byte[] reply)
        {
            if (reply == null || reply.Length != 32 || reply[1] != 0x25) return Pro22Status.Incompatible;
            // The cold device echoes the query with FF in place of 1F.
            if (reply[0] == 0xFF && reply.Skip(2).All(b => b == 0)) return Pro22Status.HubRequired;
            return reply[0] == 0x1F && reply[2] == 3 && reply[3] == 8 && reply[10] == 22
                ? Pro22Status.Ready : Pro22Status.Incompatible;
        }

        internal static Pro22Status Probe(HidDeviceInfo device, bool full)
        {
            if (!device.Is22Config) return Pro22Status.Incompatible;
            using (var session = new HidSession(device))
            {
                var fw = session.Exchange(0x16, null, 600);
                if (!Supported(fw)) return Pro22Status.Incompatible;
                var caps = new byte[32];
                caps[0] = 0x1F; caps[1] = 0x25;
                var result = Capabilities(session.ExchangeRaw(caps, 600));
                if (result != Pro22Status.Ready) return result;
                int length = full ? 800 : 100;
                byte[] matrix = new byte[length];
                for (int offset = 0; offset < length; offset += 28)
                {
                    byte n = (byte)Math.Min(28, length - offset);
                    var part = session.Exchange(18, new byte[] { (byte)(offset >> 8), (byte)offset, n }, 600);
                    Buffer.BlockCopy(part, 4, matrix, offset, n);
                }
                foreach (var key in Bindings())
                {
                    if (key.Key * 2 >= length) continue;
                    if ((matrix[key.Key * 2] * 256 + matrix[key.Key * 2 + 1]) != key.Value) return Pro22Status.Incompatible;
                }
                if (!full) return Pro22Status.Ready;
                // A layer-specific request is not a global selection. Read FF explicitly.
                var query = new byte[32];
                query[0] = 31; query[1] = 28; query[2] = 255;
                var global = session.ExchangeRaw(query, 600);
                if (global[0] != 31 || global[1] != 28 || global[3] != 255 ||
                    global[6] != 58 || global[10] != 1 || global[11] != 7) return Pro22Status.Incompatible;
                var chunk = session.Exchange(31, new byte[] { 38, 7, 0 }, 600);
                return chunk[4] == 0 && chunk[21] == 1 &&
                    System.Text.Encoding.ASCII.GetString(chunk, 5, 16) == "CXT 22E4 Bridge\0" ? Pro22Status.Ready : Pro22Status.Incompatible;
            }
        }

        internal static int Check()
        {
            var devices = HidEnumerator.Enumerate();
            if (devices.Count(d => d.Is22Input) == 1 && devices.Count(d => d.Is22Config) == 1 &&
                Probe(devices.Single(d => d.Is22Config), true) == Pro22Status.Ready)
            {
                Console.WriteLine("PASS: 22E4 Pro USB v2.0.3, 21 buttons, 12 encoder actions, hardware Enter on 8 layers and global preset 7.");
                return 0;
            }
            Console.Error.WriteLine("22E4 Pro device, layout or lighting profile mismatch. No changes made.");
            return 3;
        }
    }
}
