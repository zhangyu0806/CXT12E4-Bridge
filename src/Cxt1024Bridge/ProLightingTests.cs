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

        internal static void VerifyIdle22(byte[] colors)
        {
            var device = new Device { Large = true };
            Encoding.ASCII.GetBytes("CXT 22E4 Bridge").CopyTo(device.Slot, 0);
            var lighting = new ProLighting(device.Exchange, true);
            const uint timeout = 40u * 60u * 1000u;
            bool changed;
            Check(lighting.Sync(colors, LightingController.HasReachedIdleLightsOff(timeout - 1, 0), false, out changed) &&
                changed && device.Previews == 0, "22E4 on before 40 minutes");
            int writes = device.Writes;
            Check(lighting.Sync(colors, LightingController.HasReachedIdleLightsOff(timeout, 0), false, out changed) &&
                !changed && device.Previews == 1 && device.Writes == writes, "22E4 temporary lights-off at 40 minutes");
            Check(lighting.Sync(colors, LightingController.HasReachedIdleLightsOff(timeout + 1, timeout + 1), true, out changed) &&
                !changed && device.Clears == 1 && device.Writes == writes &&
                colors.SequenceEqual(device.Slot.Skip(17).Take(66)), "22E4 input restores white and status lights");
        }

        private static void VerifyTabLights()
        {
            var sampler = new LightingController.TabLightSampler();
            int reads = 0;
            int[] tabs = { 1, 2, 1, 0, 0, 0, 0, 0, 0, 1 };
            Func<int[]> read = delegate { reads++; return (int[])tabs.Clone(); };
            Check(sampler.Sample(2, true, 0, read) == null && reads == 0, "tmux does not read Orca tabs");
            SessionSource.ForTest(true);
            try
            {
                Check(sampler.Sample(1, true, 0, read) == null && sampler.Sample(2, false, 0, read) == null &&
                    reads == 0, "no tab scans on L1 or during idle");
                var initial = sampler.Sample(2, true, 0, read);
                Check(initial.SequenceEqual(tabs) && sampler.Sample(2, true, 499, read) == initial && reads == 1,
                    "L2 entry reads immediately and coalesces notifications");
                var tasks = Enumerable.Repeat(AiTaskState.Thinking, 10).ToArray();
                var bots = Enumerable.Repeat(AiTaskState.WaitingForInput, 8).ToArray();
                var present = Enumerable.Repeat(true, 10).ToArray();
                var online = Enumerable.Repeat(true, 8).ToArray();
                var digits = new[] { 18, 19, 20, 13, 14, 15, 8, 9, 10, 21 }; // 1..9, 0
                var cyan = new byte[] { 128, 255, 255 };
                foreach (bool numeric in new[] { false, true })
                {
                    var original = ProLighting.Colors22(tasks, present, bots, online, numeric);
                    var frame = ProLighting.Colors22(tasks, present, bots, online, numeric, initial);
                    for (int key = 1; key <= 22; key++)
                    {
                        int index = Array.IndexOf(digits, key), pos = 3 * ProLighting.Led22(key);
                        var expected = index < 0 ? original.Skip(pos).Take(3).ToArray() :
                            initial[index] == 2 ? cyan : initial[index] == 1 ? new byte[] { 0, 0, 255 } : new byte[3];
                        Check(frame.Skip(pos).Take(3).SequenceEqual(expected), "L2 tabs preserve other lights " + key);
                    }
                }
                var colors = ProLighting.Colors22(tasks, present, bots, online, true, initial);
                VerifyIdle22(colors);
                var device = new Device { Large = true };
                Encoding.ASCII.GetBytes("CXT 22E4 Bridge").CopyTo(device.Slot, 0);
                var lights = new ProLighting(device.Exchange, true);
                bool changed;
                Check(lights.Sync(colors, false, false, out changed) && changed, "tab frame verified");
                device.Pulse = (byte[])device.Slot.Clone();
                Encoding.ASCII.GetBytes("CXT 22E4 Pulse".PadRight(16,'\0')).CopyTo(device.Pulse, 0);
                for (int n = 0; n < 2; n++)
                    Check(lights.Pulse22(2, colors, delegate { return false; }) && device.Active == 58 &&
                        device.Pulse.Skip(17 + 3 * ProLighting.Led22(19)).Take(3).SequenceEqual(new byte[] { 128, 255, 112 }),
                        "L2 pulse dims the selected second tab without losing cyan");
                Check(device.Writes == 4 && device.PulseWrites == 4 && device.Switches == 8, "no rewrites per pulse");

                tabs[1] = 1; tabs[2] = 2;
                Check(sampler.Sample(2, true, 500, read) == initial, "hold transient tab change");
                tabs[2] = 1; tabs[9] = 2;
                Check(sampler.Sample(2, true, 1000, read) == initial, "skip intermediate tab frame");
                var stable = sampler.Sample(2, true, 1500, read);
                Check(stable.SequenceEqual(tabs) && ProLighting.Colors22(tasks, present, bots, online, false, stable)
                    .Skip(3 * ProLighting.Led22(21)).Take(3).SequenceEqual(cyan), "selected tenth tab lights zero");
                Check(sampler.Sample(2, true, 2000, delegate { throw new InvalidOperationException(); }) == stable &&
                    sampler.Sample(2, true, 2500, () => null).All(x => x == 0), "UIA outage clears stale positions");
                Check(sampler.Sample(1, true, 2501, read) == null && sampler.Sample(2, true, 2502, read).SequenceEqual(tabs),
                    "leaving L2 clears cached tab selection");
            }
            finally { SessionSource.ForTest(false); }
            Console.WriteLine("PASS: 22E4 Orca L2 tab positions, selection, coalescing, NUM, idle and pulse.");
        }

        private static void VerifyDualLights()
        {
            var banks = new LightingController.TaskBanks();
            var bots = new AiTaskState[8];
            var online = new bool[8];
            Check(banks.ForLayer(2) == banks.Codex && banks.Passport == banks.Codex, "tmux retains Codex bank");
            SessionSource.ForTest(true, true);
            try
            {
                int reads = 0;
                var sampler = new LightingController.TabLightSampler();
                Check(sampler.Sample(2, true, 0, delegate { reads++; return null; }) == null && reads == 0,
                    "dual L2 never polls Orca tabs");
                banks.SetOrca(new[] {
                    new TerminalSessionStatusSlot { Slot = 1, Present = true, State = AiTaskState.Thinking },
                    new TerminalSessionStatusSlot { Slot = 10, Present = true, State = AiTaskState.Completed },
                    new TerminalSessionStatusSlot { Slot = OrcaSlots.FirstBot, Present = true, State = AiTaskState.Error }
                }, bots, online);
                var chat = banks.Chats;
                Check(!banks.Passport.Present.Any(x => x), "Orca startup cannot populate Codex");
                var digits = new[] { 18, 19, 20, 13, 14, 15, 8, 9, 10, 21 };
                var green = new byte[] { 85, 255, 255 };
                var white = new byte[] { 0, 0, 255 };
                int[] smallTasks = { 1, 2, 3, 5, 6, 7 };
                for (int n = 1; n <= 10; ++n)
                {
                    banks.SetCodex(new[] { new ChatGptTaskStatusSlot {
                        Slot = n, State = AiTaskState.Completed, ThreadId = "test" } });
                    var codex = banks.ForLayer(2);
                    Check(banks.Passport == codex && codex != chat && codex.Present.Count(p => p) == (n == 10 ? 0 : 1),
                        "dual Codex and Passport stop at task nine");
                    for (int layer = 0; layer <= 7; ++layer)
                        if (layer != 2) Check(banks.ForLayer(layer) == chat, "Orca survives Codex updates " + layer);
                    var frame = ProLighting.Colors22(codex.States, codex.Present, bots, online, true, new int[10]);
                    for (int i = 0; i < digits.Length; ++i)
                        Check(frame.Skip(3 * ProLighting.Led22(digits[i])).Take(3).SequenceEqual(
                            i < 9 && n == i + 1 ? green : white), "22E4 Codex slot " + n + "/" + i);
                    Check(frame.Skip(3 * ProLighting.Led22(1)).Take(3).SequenceEqual(new byte[] { 0, 255, 255 }) &&
                        frame.Skip(3 * ProLighting.Led22(Pro22Keys.Num)).Take(3).SequenceEqual(new byte[] { 200, 255, 255 }),
                        "dual L2 preserves Bot and NUM");
                    var small = ProLighting.Colors(codex.States, codex.Present, bots, online, 2);
                    for (int k = 1; k <= 12; ++k)
                        Check(small.Skip(3 * ((k - 1) ^ 3)).Take(3).SequenceEqual(
                            n <= 6 && k == smallTasks[n - 1] ? green : white), "12E4 Pro Codex slot " + n + "/" + k);
                }
                Check(chat.States[0] == AiTaskState.Thinking && chat.States[9] == AiTaskState.Completed &&
                    chat.ThreadIds.All(id => id == null), "Orca long-press bank has no Codex identities");
                banks.SetCodex(new[] { new ChatGptTaskStatusSlot { Slot = 1, ThreadId = "test", State = AiTaskState.WaitingForInput } });
                banks.SetOrca(null, bots, online);
                Check(banks.Passport.ThreadIds[0] == "test" && banks.ForLayer(2).States[0] == AiTaskState.WaitingForInput &&
                    !banks.ForLayer(1).Present.Any(p => p) && !online.Any(p => p), "Orca disconnect preserves Codex");
                SessionSource.ForTest(true);
                Check(banks.ForLayer(2) == banks.Chats && banks.Passport == banks.Chats, "original Orca mode still uses chat bank");
            }
            finally { SessionSource.ForTest(false); }
            Console.WriteLine("PASS: Dual Orca / Codex lighting, 9+8 and 6-key layouts, independent status and ID banks.");
        }

        // Mirrors the Pro's wire format, including the device-generated trailer.
        private sealed class Device
        {
            internal byte[] Slot = new byte[96];
            internal int Writes, Previews, Clears, PulseWrites, Switches;
            internal byte[] Pulse = new byte[96];
            internal byte Active = 58;
            internal bool RejectPulse;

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
                if (p[0] == 7 || p[0] == 8)
                {
                    Check(Large && p[1] == 3 && p[2] == 2, "22E4 effect channel only");
                    Array.Copy(p,r,3);
                    if (p[0] == 7)
                    {
                        Check(p[3] == 57 || p[3] == 58, "only reserved effects");
                        Switches++;
                        Active = p[3];
                        if (Active == 57 && RejectPulse) throw new IOException("simulate lost acknowledgement");
                    }
                    r[3] = Active;
                    return r;
                }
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
                        Check((p[2] == 7 || (Large && p[2] == 6)) && p[3] < 96 && p[3] % 24 == 0, "reserved slots");
                        byte[] dest = p[2] == 7 ? Slot : Pulse;
                        r[2] = p[2];
                        r[3] = p[3];
                        if (p[1] == 0x26)
                        {
                            if (WrongOffset) r[3]++;
                            Array.Copy(dest, p[3], r, 5, 24);
                        }
                        else
                        {
                            Check(p[3] == ((p[2] == 7 ? Writes : PulseWrites) % 4) * 24, "ordered chunks");
                            if (p[2] == 7) Writes++; else PulseWrites++;
                            if (Reject) r[4] = 3;
                            else if (!IgnoreWrites) Array.Copy(p, 4, dest, p[3], 24);
                            dest[89] = 0x72;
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
            Check(!adapter.Pulse22(1,frame,delegate { return false; }) && d.Switches == 0, "no effect command on 12E4");
            Check(!largeAdapter.Pulse22(1,frame,delegate { return false; }) && large.PulseWrites == 0, "no opt-in, no pulse");
            byte[] original = (byte[])large.Slot.Clone();
            large.Pulse = (byte[])original.Clone();
            Check(!largeAdapter.Pulse22(1,frame,delegate { return false; }) && large.PulseWrites == 0, "unrelated slot untouched");
            Encoding.ASCII.GetBytes("CXT 22E4 Pulse".PadRight(16,'\0')).CopyTo(large.Pulse,0);
            int[] indices = {6,17,16,15,12,11,10,7}; // L8 then L1..L7
            byte[][] palette = {
                new byte[] {156,100,184}, new byte[] {211,255,200}, new byte[] {241,235,255},
                new byte[] {16,255,255}, new byte[] {191,255,255}, new byte[] {37,255,255},
                new byte[] {137,255,255}, new byte[] {85,255,255}
            };
            for (int layer = 0; layer < 8; ++layer)
            {
                byte[] expected = (byte[])frame.Clone();
                int pos = 3*indices[layer];
                palette[layer].CopyTo(expected,pos);
                int count = 0, before = large.PulseWrites;
                for (int n = 0; n < 5; ++n)
                {
                    Check(largeAdapter.Pulse22(layer,frame,delegate(int ms) {
                        if (ms == 120) { Check(large.Active == 58, "normal between flashes"); return false; }
                        Check(ms == 220 && large.Active == 57 && expected.SequenceEqual(large.Pulse.Skip(17).Take(66)),
                            "only the matching number pulses, including L8 and NUM purple");
                        count++;
                        return false;
                    }) && large.Active == 58 && original.SequenceEqual(large.Slot), "return to unchanged base");
                }
                Check(count == 10 && large.PulseWrites == before + 4 && large.Writes == 4, "no re-save per blink");
            }
            Check(large.Switches == 160, "two flashes per cycle without a save");
            Check(largeAdapter.Pulse22(7,frame,delegate { return true; }) &&
                large.Switches == 162 && large.Active == 58, "cancel second flash on a layer or status change");
            var green = (byte[])frame.Clone();
            new byte[] {85,255,255}.CopyTo(green,21);
            Check(largeAdapter.Sync(green,false,false,out changed) && changed &&
                largeAdapter.Pulse22(7,green,delegate { return false; }) && large.Pulse[17+23] == 112 &&
                large.Slot[17+23] == 255, "green L7 over unread green still pulses");
            Check(largeAdapter.Sync(frame,false,false,out changed), "restore test frame");
            large.Active = 57;
            Check(largeAdapter.Pulse22(7,frame,delegate { return false; }) && large.Active == 58, "recover stale active mode");
            large.RejectPulse = true;
            bool recovered = false;
            try { largeAdapter.Pulse22(7,frame,delegate { return false; }); }
            catch (IOException) { recovered = large.Active == 58; }
            Check(recovered, "restore even after a lost activation acknowledgement");
            large.RejectPulse = false;
            large.Active = 9;
            Check(!largeAdapter.Pulse22(1,frame,delegate { return false; }) && large.Active == 9, "do not interrupt another effect");
            large.Active = 58;
            large.Bound = false;
            Check(!largeAdapter.Pulse22(1,frame,delegate { return false; }), "global binding must match");
            large.Bound = true;
            large.WrongFirmware = true;
            Check(!largeAdapter.Pulse22(1,frame,delegate { return false; }), "stock v2.0.3 only");
            VerifyTabLights();
            VerifyDualLights();
            Console.WriteLine("PASS: 12E4 and 22E4 Pro lighting, both banks, readback and write guards.");
            Console.WriteLine("PASS: 22E4 original eight colors, 40 double pulses, active mode recovery and preset isolation.");
        }
    }
}
