using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Cxt1024Bridge
{
    internal static class ProLightingTests
    {
        private static void Check(bool success, string description)
        {
            if (!success) throw new InvalidOperationException("Pro lighting: " + description);
        }

        // Mirrors the Pro's wire format, including the device-generated trailer.
        private sealed class Device
        {
            internal byte[] Slot = new byte[96];
            internal int Writes, Previews, Clears;
            internal bool Bound = true, WrongFirmware, WrongOffset, Reject, IgnoreWrites;

            internal bool Large;
            internal Device()
            {
                Encoding.ASCII.GetBytes("CXT Bridge").CopyTo(Slot, 0);
                Slot[16] = 1;
                Slot[88] = 62;
                Slot[89] = 0x71;
            }

            internal byte[] Exchange(byte[] p)
            {
                Check(p.Length == 32, "packet length");
                byte[] r = new byte[32];
                if (p[0] == 0x16)
                {
                    new byte[] { 0x16, 3, 3, 0, 3 }.CopyTo(r, 0);
                    if (Large) r[2] = 2;
                    if (WrongFirmware) r[4] = 4;
                    return r;
                }
                Check(p[0] == 0x1F, "no legacy writes");
                Array.Copy(p, r, 2);
                switch (p[1])
                {
                    case 0x25:
                        new byte[] { 3, 8, 96, 16, 31, 51, 8, 16, 12 }.CopyTo(r, 2);
                        if (Large) r[10] = 22;
                        break;
                    case 0x1C:
                        Check(p[2] == 255, "query global binding");
                        new byte[] { 3, 255, 0, 62, 58, 127, 0, 1, 1, 7 }.CopyTo(r, 2);
                        if (!Bound) r[11] = 6;
                        break;
                    case 0x26:
                    case 0x27:
                        Check(p[2] == 7 && p[3] < 96 && p[3] % 24 == 0, "only reserved slot 7");
                        r[2] = 7;
                        r[3] = p[3];
                        if (p[1] == 0x26)
                        {
                            if (WrongOffset) r[3]++;
                            Array.Copy(Slot, p[3], r, 5, 24);
                        }
                        else
                        {
                            Check(p[3] == (Writes % 4) * 24, "ordered chunks");
                            Writes++;
                            if (Reject) r[4] = 3;
                            else if (!IgnoreWrites) Array.Copy(p, 4, Slot, p[3], 24);
                            Slot[89] = 0x72;
                        }
                        break;
                    case 0x1E: Check(p[2] == 0, "only dark idle preview"); Previews++; break;
                    case 0x1F: Clears++; break;
                    default: throw new InvalidOperationException("Unexpected command");
                }
                return r;
            }
        }

        internal static void Run()
        {
            var endpoint = new HidDeviceInfo { VendorId = 0x5754, ProductId = 0x12E4,
                UsagePage = 0xFFC0, Usage = 0xC1, InputReportLength = 33, OutputReportLength = 33 };
            Check(endpoint.IsCxt12E4Pro && !endpoint.IsCxt1024Raw &&
                !Cxt12E4LightingProtocol.IsCustomFirmware(endpoint), "separate Pro endpoint");
            endpoint.OutputReportLength = 32;
            Check(!endpoint.IsCxt12E4Pro, "reject mismatched report sizes");

            var tasks = new AiTaskState[6];
            var sessions = new AiTaskState[6];
            var online = Enumerable.Repeat(true, 6).ToArray();
            var white = ProLighting.Colors(tasks, online, sessions, online);
            var positions = new[] { 3, 2, 1, 7, 6, 5, 11, 10, 9, 8, 4, 0 };
            for (int i = 0; i < 12; i++)
            {
                var bank = i < 6 ? tasks : sessions;
                bank[i % 6] = AiTaskState.Completed;
                var colors = ProLighting.Colors(tasks, online, sessions, online);
                for (int j = 0; j < 12; j++)
                {
                    var expected = j == positions[i] ? new byte[] { 85, 255, 255 } : new byte[] { 0, 0, 255 };
                    Check(colors.Skip(j * 3).Take(3).SequenceEqual(expected), "unread LED position " + i);
                }
                bank[i % 6] = AiTaskState.Idle;
                Check(white.SequenceEqual(ProLighting.Colors(tasks, online, sessions, online)), "viewed returns to white");
            }

            tasks[0] = AiTaskState.Thinking;
            tasks[1] = AiTaskState.WaitingForInput;
            tasks[2] = AiTaskState.Error;
            var mixed = ProLighting.Colors(tasks, online, sessions, new bool[6]);
            Check(mixed.Take(12).SequenceEqual(new byte[] { 0,0,0, 0,255,255, 30,255,255, 170,255,255 }),
                "absent, error, waiting, thinking");
            var d = new Device();
            var adapter = new ProLighting(d.Exchange);
            bool changed;
            Check(adapter.Sync(mixed, false, true, out changed) && changed && d.Writes == 4 &&
                d.Slot[88] == 62 && d.Slot.Skip(17).Take(36).SequenceEqual(mixed), "commit and preserve brightness");
            Check(adapter.Sync(mixed, false, false, out changed) && !changed && d.Writes == 4, "skip duplicate saves");
            Check(adapter.Sync(mixed, true, false, out changed) && d.Previews == 1 && d.Writes == 4, "volatile idle");
            Check(adapter.Sync(mixed, false, true, out changed) && d.Clears == 2 && d.Writes == 4, "wake");
            Check(adapter.Sync(white, false, false, out changed) && changed && d.Writes == 8, "changed frame");

            d.WrongFirmware = true;
            Check(!adapter.Sync(mixed, false, false, out changed), "unknown version");
            d.WrongFirmware = false;
            d.Bound = false;
            Check(!adapter.Sync(mixed, false, false, out changed), "another selected preset");
            d.Bound = true;
            d.Slot[0] = 0;
            Check(!adapter.Sync(mixed, false, false, out changed) && d.Writes == 8, "preserve user presets");
            foreach (var bad in new[] { new Device { WrongOffset = true }, new Device { Reject = true },
                new Device { IgnoreWrites = true } })
            {
                bool failed = false;
                try { new ProLighting(bad.Exchange).Sync(white, false, false, out changed); }
                catch (IOException) { failed = true; }
                Check(failed && bad.Writes == (bad.WrongOffset ? 0 : bad.Reject ? 1 : 4), "bad device reply or readback");
            }
            var large = new Device { Large = true };
            var frame = ProLighting.Colors22(new AiTaskState[9], new bool[9], new AiTaskState[8], new bool[8], true);
            var largeAdapter = new ProLighting(large.Exchange, true);
            Check(!largeAdapter.Sync(frame, false, false, out changed) && large.Writes == 0, "22E4 must not take a 12E4 profile");
            Check(!new ProLighting(large.Exchange).Sync(white, false, false, out changed) && large.Writes == 0, "12E4 must not send to 22E4");
            Encoding.ASCII.GetBytes("CXT 22E4 Bridge").CopyTo(large.Slot, 0);
            large.Slot[88] = 255;
            Check(largeAdapter.Sync(frame, false, false, out changed) && changed && large.Writes == 4, "22E4 verified transfer");
            Check(large.Slot[88] == 255 && frame.SequenceEqual(large.Slot.Skip(17).Take(66)), "all LEDs, preserve brightness");
            Check(largeAdapter.Sync(frame, false, false, out changed) && !changed && large.Writes == 4, "no repeated save");
            Console.WriteLine("PASS: 12E4 and 22E4 Pro lighting, both banks, readback and write guards.");
        }
    }
}
