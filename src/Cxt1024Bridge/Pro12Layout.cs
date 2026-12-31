using System;
using System.IO;
using System.Linq;

namespace Cxt1024Bridge
{
    // Read-only initialization check for stock 12E4 Pro. There is no VIA
    // write, firmware upload or preset selection in this path.
    internal static class Pro12Layout
    {
        internal const string Preference = "12e4-pro-auto-hub.txt";
        private static readonly int[] EncoderKeys = { 19,21,14, 22,24,17, 16,18,20, 13,15,23 };

        internal static bool Supported(byte[] fw)
        {
            return fw != null && fw.Length == 32 && fw[0] == 0x16 && fw[1] == 3 &&
                fw[2] == 3 && fw[3] == 0 && fw[4] == 3 && fw[18] == 8;
        }

        internal static Pro22Status Capabilities(byte[] caps)
        {
            if (caps == null || caps.Length != 32 || caps[1] != 0x25) return Pro22Status.Incompatible;
            if (caps[0] == 0xFF && caps.Skip(2).All(x => x == 0)) return Pro22Status.HubRequired;
            return caps[0] == 0x1F && caps[2] == 3 && caps[3] == 8 && caps[4] == 96 &&
                caps[5] == 16 && caps[7] == 51 && caps[10] == 12 ? Pro22Status.Ready : Pro22Status.Incompatible;
        }

        internal static bool Matches(byte[] layout)
        {
            if (layout == null || layout.Length != 72) return false;
            // 4 rows of 9 cells. Leave the fourth row's vendor markers alone.
            Func<int,int> key = i => 256 * layout[2 * i] + layout[2 * i + 1];
            for (int i = 0; i < 12; i++)
            {
                if (key(i / 4 * 9 + i % 4) != 0x68 + i) return false;
                if (key(i / 3 * 9 + 4 + i % 3) != 0x1168 + EncoderKeys[i] - 13) return false;
            }
            return true;
        }

        internal static Pro22Status Probe(HidDeviceInfo device, out bool matches)
        {
            matches = false;
            if (!device.IsCxt12E4Pro) return Pro22Status.Incompatible;
            using (var session = new HidSession(device))
            {
                if (!Supported(session.Exchange(0x16, null, 600))) return Pro22Status.Incompatible;
                var packet = new byte[32]; packet[0] = 0x1F; packet[1] = 0x25;
                var result = Capabilities(session.ExchangeRaw(packet, 600));
                if (result != Pro22Status.Ready) return result;
                var layout = new byte[72];
                for (byte offset = 0; offset < 72; offset += 24)
                {
                    var r = session.Exchange(18, new byte[]{ 0, offset, 24 }, 600);
                    Buffer.BlockCopy(r, 4, layout, offset, 24);
                }
                matches = Matches(layout);
                return Pro22Status.Ready;
            }
        }

        // Called only during device discovery. The lighting thread owns both
        // configuration reads and recovery so that writes cannot overlap them.
        internal static bool Initialize(HidDeviceInfo device, Pro22Recovery recovery, long now)
        {
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(Logger.LogPath), Preference)))
            {
                recovery.Observe(null, Pro22Status.Incompatible, now);
                return true;
            }
            if (!recovery.OwnsHub && Pro22Hub.Running()) return false;
            bool matches;
            Pro22Status status;
            try { status = Probe(device, out matches); }
            catch
            {
                recovery.Observe(device.Path, Pro22Status.Transient, now);
                throw;
            }
            recovery.Observe(device.Path, status, now);
            if (status == Pro22Status.Ready)
            {
                if (matches) Logger.Info("12E4 Pro USB v3.0.3: verified F13-F24 and all 12 encoder actions.");
                else Logger.Warn("12E4 Pro USB keymap differs from the Bridge layout. Preserving device settings.");
            }
            return status != Pro22Status.HubRequired;
        }
    }
}
