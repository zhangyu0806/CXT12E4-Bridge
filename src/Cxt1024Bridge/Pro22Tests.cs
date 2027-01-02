using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Cxt1024Bridge
{
    internal static class Pro22Tests
    {
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("22E4 Pro: " + message);
        }

        private sealed class FakeHub : IPro22Hub
        {
            internal bool Background = true;
            internal int Disposals, Stops;
            public bool StillBackground() { return Background; }
            public void Dispose() { Disposals++; if (Background) Stops++; }
        }

        private static void Reconnect()
        {
            var fw = new byte[32];
            fw[0] = 0x16; fw[1] = 3; fw[2] = 2; fw[4] = 3; fw[18] = 8;
            Check(Pro22Layout.Supported(fw), "stock 22E4 firmware");
            fw[2] = 3;
            Check(!Pro22Layout.Supported(fw), "reject 12E4 Pro firmware");
            Check(Pro12Layout.Supported(fw) && Pro12Layout.Preference != Pro22Hub.Preference, "12E4 Pro firmware and separate pin");
            fw[4] = 4;
            Check(!Pro12Layout.Supported(fw), "12E4 Pro unknown revision");
            fw[4] = 3; fw[2] = 2;
            Check(!Pro12Layout.Supported(fw), "12E4 Pro excludes 22E4");
            fw[2] = 2; fw[4] = 4;
            Check(!Pro22Layout.Supported(fw), "reject unknown firmware");
            var caps = new byte[32];
            caps[0] = 0xFF; caps[1] = 0x25;
            var refused = Pro22Layout.Capabilities(caps);
            Check(Pro12Layout.Capabilities(caps) == Pro22Status.HubRequired, "12E4 cold FF 25");
            var layout = new byte[72];
            byte[] turns = { 0x6E,0x70,0x69, 0x71,0x73,0x6C, 0x6B,0x6D,0x6F, 0x68,0x6A,0x72 };
            for (int i = 0; i < 12; i++)
            {
                layout[i/4*18 + i%4*2 + 1] = (byte)(104+i);
                int pos = i/3*18 + 8 + i%3*2;
                layout[pos] = 0x11; layout[pos+1] = turns[i];
            }
            Check(Pro12Layout.Matches(layout) && !Pro12Layout.Matches(new byte[71]), "12E4 buttons and encoder sequence");
            layout[62] = 0;
            Check(!Pro12Layout.Matches(layout), "12E4 wrong K4 modifier");
            layout[62] = 0x11; layout[1] = 0;
            Check(!Pro12Layout.Matches(layout), "12E4 wrong F13");
            var cap12 = new byte[32];
            new byte[] { 31,37,3,8,96,16,31,51,8,16,12 }.CopyTo(cap12,0);
            Check(Pro12Layout.Capabilities(cap12) == Pro22Status.Ready, "12E4 ready");
            cap12[10] = 22;
            Check(Pro12Layout.Capabilities(cap12) == Pro22Status.Incompatible, "12E4 excludes 22-key reports");
            cap12[0] = 255;
            Check(Pro12Layout.Capabilities(cap12) == Pro22Status.Incompatible, "12E4 rejects malformed refusal");
            var owned12 = new FakeHub();
            using (var guard12 = new Pro22Recovery(delegate { return owned12; }, false, "12E4 Pro"))
            {
                guard12.Observe("pro12", Pro12Layout.Capabilities(caps), 0);
                Check(!guard12.OwnsHub, "one cold response does not launch");
                guard12.Observe("pro12", Pro12Layout.Capabilities(caps), 3000);
                Check(guard12.OwnsHub, "12E4 Pro cold connection starts Hub once");
                guard12.Observe("pro12", Pro22Status.Ready, 6000);
                Check(!guard12.OwnsHub && owned12.Stops == 1, "12E4 Pro initialization releases Hub");
            }
            Check(refused == Pro22Status.HubRequired, "cold FF 25 response");
            caps[1] = 0x26;
            Check(Pro22Layout.Capabilities(caps) == Pro22Status.Incompatible, "unrelated refusal");
            caps[1] = 0x25; caps[2] = 3;
            Check(Pro22Layout.Capabilities(caps) == Pro22Status.Incompatible, "malformed refusal");
            caps[0] = 0x1F; caps[3] = 8; caps[10] = 12;
            Check(Pro22Layout.Capabilities(caps) == Pro22Status.Incompatible, "wrong key count");
            caps[10] = 22;
            Check(Pro22Layout.Capabilities(caps) == Pro22Status.Ready, "normal capabilities");

            var hubs = new List<FakeHub>();
            using (var recovery = new Pro22Recovery(delegate
            {
                var hub = new FakeHub();
                hubs.Add(hub);
                return hub;
            }))
            {
                recovery.Observe("A", Pro22Status.Ready, 0);
                recovery.Observe("A", refused, 1);
                recovery.Observe("A", Pro22Status.Transient, 2);
                recovery.Observe("A", refused, 3);
                recovery.Observe("B", refused, 4);
                Check(hubs.Count == 0, "require consecutive refusals on the same connection");
                recovery.Observe("B", refused, 5);
                recovery.Observe("B", refused, 6);
                Check(hubs.Count == 1 && hubs[0].Disposals == 0, "one background Hub");
                recovery.Observe("B", Pro22Status.Ready, 7);
                Check(hubs[0].Stops == 1, "release before listening");
                recovery.Observe("B", refused, 8);
                recovery.Observe("B", refused, 9);
                recovery.Observe(null, Pro22Status.Transient, 10);
                Check(hubs[1].Stops == 1, "release on unplug");
                recovery.Observe("B", refused, 11);
                recovery.Observe("B", refused, 12);
                hubs[2].Background = false;
                recovery.Observe("B", refused, 13);
                recovery.Observe("B", refused, 14);
                Check(hubs.Count == 3 && hubs[2].Disposals == 1 && hubs[2].Stops == 0, "leave user Hub running");
                recovery.Observe("C", refused, 15);
                recovery.Observe("C", refused, 16);
            }
            Check(hubs.Count == 4 && hubs[3].Stops == 1 && hubs.All(h => h.Disposals == 1), "shutdown releases once");

            var timed = new FakeHub();
            int launches = 0;
            using (var recovery = new Pro22Recovery(delegate { launches++; return timed; }))
            {
                recovery.Observe("A", refused, 0);
                recovery.Observe("A", refused, 1);
                recovery.Observe("A", refused, Pro22Recovery.TimeoutMs);
                Check(timed.Stops == 0, "allow slow startup");
                for (int i = 1; i <= 3; i++) recovery.Observe("A", refused, Pro22Recovery.TimeoutMs + i);
                Check(launches == 1 && timed.Stops == 1, "timeout without relaunch loop");
            }
            int checks = 0;
            using (var recovery = new Pro22Recovery(delegate { checks++; return null; }))
            {
                for (int i = 0; i < 6; i++) recovery.Observe("A", refused, i);
                Check(checks == 1, "existing or unapproved Hub is not retried");
            }
            CheckHubPins();
            Console.WriteLine("PASS: 22E4 Pro reconnect, cold responses, Hub ownership, timeout and pins (simulated).");
        }

        private static void CheckHubPins()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cxt22-" + Guid.NewGuid().ToString("N"));
            string preference = Path.Combine(dir, Pro22Hub.Preference);
            string exe = Path.Combine(dir, "binary"), app = Path.Combine(dir, "resources");
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(exe, "fake");
                File.WriteAllText(app, "assets");
                Check(!Pro22Hub.Approved(preference, exe, app), "no automatic launch by default");
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    File.WriteAllLines(preference, new[] { exe, app }.Select(path =>
                        BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant()));
                Check(Pro22Hub.Approved(preference, exe, app), "both pinned files match");
                File.AppendAllText(exe, "!");
                Check(!Pro22Hub.Approved(preference, exe, app), "changed executable");
                File.WriteAllText(exe, "fake");
                File.AppendAllText(app, "!");
                Check(!Pro22Hub.Approved(preference, exe, app), "changed resources");
            }
            finally
            {
                File.Delete(preference);
                File.Delete(exe);
                File.Delete(app);
                Directory.Delete(dir);
            }
        }

        private static void CheckK4Joystick()
        {
            byte[] matrix = new byte[800];
            Action<int, int> set = (index, code) =>
            {
                matrix[2 * index] = (byte)(code >> 8);
                matrix[2 * index + 1] = (byte)(code & 255);
            };
            foreach (var key in Pro22Layout.Bindings()) set(key.Key, key.Value);
            bool js;
            Check(matrix[72] == 0x74 && matrix[73] == 22 && matrix[74] == 0x74 && matrix[75] == 21 &&
                matrix[84] == 0x11 && matrix[85] == 0x72, "K4 clockwise, counterclockwise and unchanged press");
            Check(Pro22Layout.Matches(matrix, out js) && js &&
                Pro22Layout.Matches(matrix.Take(100).ToArray(), out js) && js, "full and reconnect layouts");
            set(36, 0x116A);
            Check(!Pro22Layout.Matches(matrix, out js), "reject mixed K4 directions");
            set(37, 0x1168);
            Check(Pro22Layout.Matches(matrix, out js) && !js, "accept complete legacy mapping");
            set(42, 0);
            Check(!Pro22Layout.Matches(matrix, out js), "still validate K4 press");

            int prior = 0;
            EncoderGesture? turn;
            for (int i = 0; i < 100; i++)
            {
                ushort button = (ushort)(i < 50 ? 22 : 23);
                int mask = Pro22Input.Decode(new ushort[] { 3, 17, 21, button, 32 }, 5, true, ref prior, out turn);
                Check(mask == ((1 << 3) | (1 << 17) | (1 << 21)) &&
                    turn == (i < 50 ? EncoderGesture.CounterClockwise : EncoderGesture.Clockwise),
                    "K4 direction and independent NUM, FN and zero");
                Check(Pro22Input.Decode(new ushort[] { button }, 1, true, ref prior, out turn) == 0 &&
                    !turn.HasValue, "holding a direction does not repeat");
                Check(Pro22Input.Decode(new ushort[] { button }, 0, true, ref prior, out turn) == 0 &&
                    !turn.HasValue, "release ignores stale report buffer");
            }
            Pro22Input.Decode(new ushort[] { 22, 23 }, 2, true, ref prior, out turn);
            Check(!turn.HasValue, "conflicting detents");
            Pro22Input.Decode(new ushort[] { 22 }, 1, true, ref prior, out turn);
            Check(!turn.HasValue, "no phantom turn on partial release");
            Pro22Input.Decode(new ushort[] { 23 }, 1, true, ref prior, out turn);
            Check(turn == EncoderGesture.Clockwise, "immediate reversal");
            Pro22Input.Decode(new ushort[] { 22 }, 1, false, ref prior, out turn);
            Check(!turn.HasValue, "legacy devices ignore extra joystick buttons");
            Console.WriteLine("PASS: 22E4 K4 joystick pair, 100 detents, reversals, releases, NUM and legacy mapping.");
        }

        private static void CheckK4()
        {
            Check(K4Scroll.Browser("Dia") && K4Scroll.Browser("msedge") &&
                !K4Scroll.Browser("WindowsTerminal") && !K4Scroll.Browser("DiaHelper"), "K4 browser routing");
            int now = 0;
            Func<bool> current = () => true;
            Func<int> clock = () => now;
            Action tick = () => now++;
            Check(K4Scroll.Ready(current, () => now >= 4 && now <= 12, clock, tick) &&
                now >= 18 && now < 60, "next detent restarts the Ctrl quiet interval");
            now = 0;
            Check(!K4Scroll.Ready(current, () => true, clock, tick) && now == 60, "held Ctrl expires");
            now = 0;
            Check(!K4Scroll.Ready(() => now < 4, () => false, clock, tick), "discard when changing foreground");

            int sends = 0;
            var target = new IntPtr(9);
            foreach (int notch in new[] { 1, 2, 4, 7, 10 })
            foreach (int sign in new[] { -1, 1 })
            {
                int delta = sign * 120 * notch;
                Func<IntPtr, uint, IntPtr, IntPtr, bool> send = delegate(IntPtr page, uint message, IntPtr wp, IntPtr lp)
                {
                    sends++;
                    Check(page == target && message == 0x020A, "direct browser wheel");
                    Check((wp.ToInt32() & 0xFFFF) == 0 && (wp.ToInt32() >> 16) == delta,
                        "unmodified wheel direction and acceleration");
                    Check(unchecked((short)lp.ToInt32()) == -500 && (lp.ToInt32() >> 16) == -1050,
                        "negative screen coordinates");
                    return true;
                };
                Check(K4Scroll.Post(target, delta, -500, -1050, current, () => false, send), "K4 sent");
                Check(!K4Scroll.Post(target, delta, 0, 0, current, () => true, send), "late Ctrl rejected");
                Check(!K4Scroll.Post(target, delta, 0, 0, () => false, () => false, send), "late focus switch");
                Check(!K4Scroll.Post(IntPtr.Zero, delta, 0, 0, current, () => false, send), "missing page");
            }
            Check(sends == 10, "one message for each valid turn");

            var native = new List<int>();
            foreach (int delta in new[] { 120, -120, 240, -480, 840, -1200 })
            {
                now = 0;
                Check(K4Scroll.NativeTurn(delta, current, () => now >= 3 && now <= 10, clock, tick,
                    native.Add) && now >= 16, "Dia waits for next detent Ctrl to clear");
            }
            Check(native.SequenceEqual(new[] { 120, -120, 240, -480, 840, -1200 }),
                "one native notch burst per Dia gesture with signed acceleration");
            now = 0;
            Check(!K4Scroll.NativeTurn(120, current, () => true, clock, tick, native.Add),
                "Dia skips a held Ctrl");
            now = 0;
            Check(!K4Scroll.NativeTurn(-120, () => now < 4, () => false, clock, tick, native.Add),
                "Dia drops a stale or moved target");
            now = 0;
            int samples = 0;
            Check(!K4Scroll.NativeTurn(120, current, () => ++samples == 8, clock, tick, native.Add)
                && native.Count == 6, "Dia last-moment Ctrl blocks native input without fallback");
            Console.WriteLine("PASS: K4 Dia native wheel, late Ctrl, held Ctrl, stale hover and no double delivery.");
            Console.WriteLine("PASS: 22E4 K4 direct browser scroll, Ctrl races, direction, acceleration and signed coordinates.");
        }

        private static void CheckOrcaScroll()
        {
            var speed = new OrcaScrollSpeed();
            var window = new IntPtr(1);
            const EncoderGesture up = EncoderGesture.CounterClockwise, down = EncoderGesture.Clockwise;
            int now = int.MaxValue - 60;
            Func<int, EncoderGesture, int> turn = (gap, direction) =>
                speed.Receive(now = unchecked(now + gap), 1, direction, window, 1, 1);
            var fast = new[] { 1, 2, 4, 7, 10, 10 };
            foreach (int expected in fast) Check(turn(27, up) == expected, "Orca K4 speed across tick wrap");
            Check(turn(70, up) == 4 && turn(130, up) == 2 && turn(180, up) == 1, "slowing and pause reset");
            Check(turn(25, up) == 2 && turn(25, down) == 1 && turn(25, down) == 2, "reverse reset");
            turn(12, EncoderGesture.Press);
            Check(turn(25, down) == 1, "press resets speed");
            foreach (int gap in new[] { 60, 61, 100, 101, 179, 180 })
            {
                turn(250, up);
                int last = 0;
                for (int i = 0; i < 15; i++) last = turn(gap, up);
                Check(last == (gap <= 60 ? 10 : gap <= 100 ? 4 : gap < 180 ? 2 : 1), "cadence cap");
            }
            Check(speed.Receive(++now, 2, up, window, 1, 1) == 1 &&
                speed.Receive(++now, 2, up, window, 1, 2) == 1 &&
                speed.Receive(++now, 2, up, window, 2, 2) == 1 &&
                speed.Receive(++now, 2, up, new IntPtr(2), 2, 2) == 1, "layer, title, generation and HWND reset");

            double target;
            foreach (double view in new[] { 0.5, 5, 20, 40 })
            foreach (int sign in new[] { -1, 1 })
            {
                // The same burst should cover 68% of the visible height on
                // both short and long pages, irrespective of queue grouping.
                Check(K4Scroll.OrcaTarget(50, view, sign * 120 * fast.Sum(), out target), "valid scroll dimensions");
                double screens = (50 - target) / 100 * (100 - view) / view;
                Check(Math.Abs(screens - sign * 0.68) < 1e-9, "distance measured in viewports");
                double separate = 50;
                foreach (int gain in fast)
                    Check(K4Scroll.OrcaTarget(separate, view, sign * 120 * gain, out separate), "per-detent conversion");
                Check(Math.Abs(separate - target) < 1e-9, "merging preserves distance");
            }
            Check(K4Scroll.OrcaTarget(3, 50, 1200, out target) && target == 0 &&
                K4Scroll.OrcaTarget(98, 99, -120, out target) && target == 100, "clamp top and bottom");
            foreach (double bad in new[] { -1, 0, 100, 101, double.NaN, double.PositiveInfinity })
                Check(!K4Scroll.OrcaTarget(50, bad, 120, out target), "ignore invalid viewport");
            Check(!K4Scroll.OrcaTarget(-1, 25, 120, out target) &&
                !K4Scroll.OrcaTarget(double.NaN, 25, -120, out target) &&
                !K4Scroll.OrcaTarget(50, 25, 0, out target), "invalid position or zero delta");

            using (var release = new ManualResetEvent(false))
            using (var done = new ManualResetEvent(false))
            using (var queue = new ActionDispatcher())
            {
                var events = new List<int>();
                int time = 0;
                Action<EncoderGesture, int> enqueue = (gesture, weight) =>
                    queue.EnqueueOrcaTurn(window, 1, 1, 1, 4, gesture,
                        units => events.Add(gesture == up ? units : -units), () => Volatile.Read(ref time), weight);
                queue.Enqueue(delegate { release.WaitOne(3000); });
                try
                {
                    enqueue(up, 1);
                    time = 150; enqueue(up, 2);
                    time = 260; // No late replay even when the last tick is fresh.
                    foreach (int gain in fast) { enqueue(up, gain); time += 25; }
                    enqueue(down, 1);
                    queue.Enqueue(() => events.Add(99));
                    enqueue(down, 1);
                    queue.Enqueue(() => done.Set());
                }
                finally { release.Set(); }
                Check(done.WaitOne(2000) && events.SequenceEqual(new[] { 34, -1, 99, -1 }),
                    "short wheel expiry, weighted backlog, direction and press barriers");
            }
            Console.WriteLine("PASS: Orca K4 speed, viewport distance, bounds, context changes and weighted queue.");
        }

        private static void CheckOrcaInputs()
        {
            bool previous = SessionSource.Orca;
            try
            {
                SessionSource.ForTest(true);
                var window = new IntPtr(15);
                long generation = 1;
                var events = new List<string>();
                var decoder = new PrivateTriggerDecoder();
                using (var processor = new TriggerProcessor(() => 1, () => window, () => generation, delegate { },
                    (layer, encoder, gesture, foreground, epoch) => events.Add(encoder + "." + (int)gesture),
                    delegate { }, delegate { }, delegate { }))
                {
                    var layout = Pro22Layout.Bindings();
                    Action<int, int> detent = delegate(int offset, int time)
                    {
                        var context = new PrivateInputContext { Foreground = window, Generation = generation };
                        int key = PrivateTriggerDecoder.FirstPrivateKey + layout[offset] - 0x1168;
                        decoder.Process(Vk.RightControl, true, true, time, context);
                        decoder.Process(key, true, true, time + 1, context);
                        decoder.Process(key, false, true, time + 2, context);
                        var released = decoder.Process(Vk.RightControl, false, false, time + 3, context);
                        Check(released.Triggers.Count == 1, "single completed encoder packet");
                        processor.Process(released.Triggers[0]);
                    };
                    detent(6, 0); detent(6, 20); detent(6, 55); detent(7, 65);
                    detent(16, 100); detent(16, 160); detent(17, 180);
                    detent(26, 210); detent(27, 230);
                    foreach (int offset in new[] { 15, 40, 41, 42 }) detent(offset, 240 + offset);
                    Check(string.Join(",", events) == "1.2,1.2,1.0,2.2,2.2,2.0,3.2,3.0,1.1,2.1,3.1,4.1",
                        "Orca encoder matrix, detents, bounce, reversal and all four presses");
                    events.Clear();
                    detent(6, 320);
                    generation += 2; // Orca -> another app -> same Orca window
                    detent(6, 330);
                    processor.Process(new BridgeTrigger { Number = 2, IsEncoder = true, IsDown = true,
                        EncoderGesture = EncoderGesture.Clockwise, Timestamp = 340, HasReceiptContext = true,
                        ReceiptContextGeneration = generation - 2, ReceiptForeground = window });
                    detent(16, 350);
                    Check(string.Join(",", events) == "1.2,1.2,2.2", "new context starts its own debounce interval");
                }

                Check(ActionEngine.BatchOrcaTurn(1,1,EncoderGesture.Clockwise) &&
                    ActionEngine.BatchOrcaTurn(1,2,EncoderGesture.CounterClockwise) &&
                    ActionEngine.BatchOrcaTurn(2,1,EncoderGesture.Clockwise) &&
                    !ActionEngine.BatchOrcaTurn(2,2,EncoderGesture.Clockwise) &&
                    !ActionEngine.BatchOrcaTurn(1,1,EncoderGesture.Press) &&
                    !ActionEngine.BatchOrcaTurn(1,4,EncoderGesture.Clockwise) &&
                    !ActionEngine.IsOrcaLayer(0), "batch only model and chat turns");

                // Exercise the same short-tap path as Pro22Input, including
                // remappable keys, without opening a live chat or sending keys.
                events.Clear();
                var keys = new Pro22Keys((kind, n) => events.Add(kind + n));
                keys.WorkTap = key => events.Add(Pro22Keys.ControlId(key));
                foreach (int layer in new[] { 1, 2 })
                {
                    foreach (int key in new[] { 13, 14 })
                    {
                        keys.Update(1 << key, 0, layer); keys.Update(0, 90, layer);
                        keys.Update(1 << key, 100, layer); keys.Update(0, 750, layer);
                    }
                    int fn = 1 << Pro22Keys.Fn;
                    keys.Update(fn, 800, layer); keys.Update(fn | 1 << 21, 1700, layer);
                    keys.Update(0, 1750, layer);
                    Check(string.Join(",", events) == "button.5,orca4,button.6,orca5,orcaNew0",
                        "Orca 04 and 05 short controls, long slots and FN+0");
                    events.Clear();
                }
                CheckOrcaTurnQueue();
                CheckOrcaScroll();
            }
            finally { SessionSource.ForTest(previous); }
            Console.WriteLine("PASS: 22E4 Orca physical encoder decoding, L1/L2 chat 04/05, FN+0 and slow UI turn batches.");
        }

        private static void CheckOrcaTurnQueue()
        {
            using (var release = new ManualResetEvent(false))
            using (var done = new ManualResetEvent(false))
            using (var queue = new ActionDispatcher())
            {
                int now = 0;
                var events = new List<int>();
                var window = new IntPtr(1);
                Action<int, int, EncoderGesture> turn = (generation, encoder, gesture) =>
                    queue.EnqueueOrcaTurn(window, generation, 1, 1, encoder, gesture,
                        count => events.Add((gesture == EncoderGesture.Clockwise ? 1 : -1) * (encoder * 10 + count)),
                        () => Volatile.Read(ref now));
                queue.Enqueue(delegate { release.WaitOne(3000); });
                try
                {
                    turn(1, 1, EncoderGesture.Clockwise); // expires
                    now = ActionDispatcher.OrcaTurnLifetimeMilliseconds + 1;
                    turn(1, 1, EncoderGesture.Clockwise);
                    now += 80;
                    turn(1, 1, EncoderGesture.Clockwise);
                    queue.Enqueue(() => events.Add(99)); // press barrier
                    turn(1, 1, EncoderGesture.Clockwise);
                    turn(1, 1, EncoderGesture.CounterClockwise);
                    turn(1, 2, EncoderGesture.CounterClockwise);
                    turn(1, 2, EncoderGesture.CounterClockwise);
                    turn(3, 2, EncoderGesture.CounterClockwise);
                    queue.Enqueue(() => done.Set());
                    now += 500; // slower than the ordinary wheel lifetime
                }
                finally { release.Set(); }
                Check(done.WaitOne(2000) && events.SequenceEqual(new[] { 12, 99, 11, -11, -22, -21 }),
                    "coalesced turns preserve presses, direction, context, order and expiry");
            }
        }

        internal static void Run()
        {
            Reconnect();
            CheckK4Joystick();
            CheckK4();
            CheckOrcaInputs();
            var events = new List<string>();
            var keys = new Pro22Keys((name, slot) => events.Add(name + slot));
            Action<string> expect = delegate(string what)
            {
                Check(string.Join(",", events) == what, "expected " + what + ", got " + string.Join(",", events));
                events.Clear();
            };
            var layout = Pro22Layout.Bindings();
            Check(layout.Count == 41 && Enumerable.Range(0, 8).All(i => layout[50*i+44] == 40), "native Enter");
            Check(!layout.ContainsKey(5) && !layout.ContainsKey(25) && !layout.ContainsKey(35) && !layout.ContainsKey(45), "vendor markers");
            int[] sessions = { 1,2,6,7,11,12,16,17 };
            int[] digits = { 18,19,20,13,14,15,8,9,10 };
            for (int layer = 0; layer < 8; layer++)
            {
                foreach (int key in sessions.Concat(digits))
                {
                    int m = 1 << key;
                    keys.Update(m,0,layer); keys.Update(m,649,layer); expect("");
                    keys.Update(m,650,layer); keys.Update(m,900,layer); keys.Update(0,910,layer);
                    expect(sessions.Contains(key) ? "tmux" + (Array.IndexOf(sessions,key)+1) : "focus" + (Array.IndexOf(digits,key)+1));
                }
            }
            foreach (int key in digits)
            {
                keys.Update(1<<key,0,1); keys.Update(0,40,1); expect("task" + (Array.IndexOf(digits,key)+1));
            }
            var prt = Pro22Keys.ClipboardShortcut(1,1,"ChatGPT");
            var scr = Pro22Keys.ClipboardShortcut(1,2,"ChatGPT");
            Check(prt.Key == Vk.C && prt.Modifiers == (DesktopShortcutModifiers.Control | DesktopShortcutModifiers.Alt)
                && !prt.IsCopyQ, "PRT Ctrl+Alt+C");
            Check(scr.Key == Vk.V && scr.Modifiers == DesktopShortcutModifiers.Control && !scr.IsCopyQ,
                "SCR Ctrl+V, no pin, refocus or submit");
            Check(Pro22Keys.ClipboardShortcut(0,2,"PixPin") == null, "no recursive pins");
            Check(Pro22Keys.ClipboardShortcut(0,2,"browser").Modifiers == prt.Modifiers, "other work layers unchanged");
            int fn = 1<<17;
            foreach (int key in new[] {1,2})
            {
                keys.Update(1<<key,0,1); keys.Update(0,60,1); expect("left"+key);
                keys.Update(fn,0,1); keys.Update(fn | 1<<key,50,1); keys.Update(0,110,1);
                expect("taskbar"+(key+9));
                keys.Update(1<<key,0,1); keys.Cancel(); keys.Update(0,100,0); expect("");
            }
            var l1Taps = new Dictionary<int,string> {
                {6,"codex4"}, {7,"sideChat0"}, {11,"codex11"},
                {12,"codex10"}, {16,"codex9"}, {17,""}
            };
            foreach (int key in l1Taps.Keys)
            {
                keys.Update(1<<key,0,1); keys.Update(0,649,1);
                expect(l1Taps[key]);
                keys.Update(1<<key,0,2); keys.Update(0,100,2);
                expect(key==17 ? "" : "left"+Pro22Keys.Session[key]);
                keys.Update(1<<key,0,1); keys.Cancel(); keys.Update(0,100,2); expect("");
            }
            foreach (int key in new[] {12,16})
            {
                keys.Update(fn,0,1); keys.Update(fn | 1<<key,60,1); keys.Update(0,720,1); expect("");
            }
            foreach (int key in new[]{ 4,5,21,18,10 })
            {
                keys.Update(fn,10,1); keys.Update(fn | 1<<key,150,1); keys.Update(fn,210,1); keys.Update(0,890,1);
                expect(key==18 ? "taskbar1" : key==10 ? "taskbar9" : "");
                if (key == 4 || key == 5 || key == 21)
                {
                    keys.Update(fn | 1<<key,10,1); keys.Update(1<<key,205,1); keys.Update(0,885,1); expect("");
                    keys.Update(1<<key,0,1); keys.Update(0,55,1);
                    expect(key==4 ? "codex9" : key==5 ? "codex10" : "codex12");
                }
            }
            keys.Update(1<<18,0,1); keys.Cancel(); keys.Update(0,800,2); expect("");
            keys.Update(1<<18,0,2); keys.Update(0,100,2); expect("mapped9");
            keys.Update(8,0,1); keys.Update(8,90,1); keys.Update(0,110,1); expect("num1");
            Check(Pro22Keys.Character(1) == "+" && Pro22Keys.Character(2) == "-" &&
                Pro22Keys.Character(17) == "." && Pro22Keys.Character(21) == "0", "calculator");
            for (int key = 1; key <= 21; key++)
            {
                if (key == 3) continue;
                keys.Update(1<<key,0,5); keys.Update(0,Pro22Keys.Session[key]>0 ? 649 : 1000,5);
                expect("number"+key);
            }
            keys.Update(fn,0,5); keys.Update(0,651,5); expect("tmux8");
            foreach (int key in new[] {6,7,11,12,16})
            {
                keys.Update(1<<key,0,1); keys.Update(0,80,1); expect("number"+key);
                keys.Update(1<<key,0,1); keys.Update(0,650,1); expect("tmux"+Pro22Keys.Session[key]);
            }
            keys.Update(2,0,3); keys.Update(2 | (1<<8),60,3); keys.Update(0,110,3); expect("number1,number8");
            keys.Update(8,0,2); keys.Update(0,100,2); expect("num0");
            var task = Enumerable.Repeat(AiTaskState.Completed,9).ToArray();
            var term = Enumerable.Repeat(AiTaskState.Thinking,8).ToArray();
            var present = Enumerable.Repeat(true,9).ToArray();
            var online = Enumerable.Repeat(true,8).ToArray();
            var work = ProLighting.Colors22(task,present,term,online,false);
            var num = ProLighting.Colors22(task,present,term,online,true);
            Check(work.Length == 66 && Enumerable.Range(1,22).Select(ProLighting.Led22).Distinct().Count()==22, "LED coverage");
            Check(new[] {17,16,15,12,11,10,7,6,5}.All(i => work[i*3]==85), "digit lights");
            Check(new[] {4,3,9,8,14,13,19,18}.All(i => work[i*3]==170), "session lights");
            Check(num[6]==200 && num[7]==255 && num[8]==255 &&
                work[6]==0 && work[7]==0 && work[8]==255 &&
                Enumerable.Range(0,66).All(i => i/3==2 || num[i]==work[i]), "NUM white at rest, purple in numeric mode, all other LEDs unchanged");
            var idle = ProLighting.Colors22(Enumerable.Repeat(AiTaskState.Idle,9).ToArray(), present,
                Enumerable.Repeat(AiTaskState.Idle,8).ToArray(), online, false);
            Check(Enumerable.Range(0,66).All(i => idle[i] == (i%3 == 2 ? 255 : 0)), "uniform white on all 22 keys");
            var empty = ProLighting.Colors22(task,new bool[9],term,new bool[8],false);
            Check(Enumerable.Range(1,22).All(k => empty[3*ProLighting.Led22(k)+2] ==
                (new[] {3,4,5,21,22}.Contains(k) ? 255 : 0)), "absent slots stay off, all five fixed keys use full white");
            try
            {
                Pro22Input.Attached = true;
                var registry = new ChatGptTaskSlotRegistry(n => Enumerable.Range(1,9)
                    .Select(i => new ChatGptThreadSlot { Id=i.ToString(), RecencyAtMilliseconds=100-i }).ToList());
                Check(registry.Snapshot().Count==9 && registry.GetSlot(9).Id=="9","nine stable tasks");
                var panes = new List<TerminalPaneSnapshot> {
                    new TerminalPaneSnapshot { SessionName="08-work", SessionId="$88", PaneId="%88" } };
                var slots = TerminalSixSessionStatusMonitor.ReadSlots(null,panes);
                Check(slots.Count==8 && slots[7].Present,"session eight");
                Pro22Input.Attached=false;
                Check(registry.Snapshot().Count==6 && registry.GetSlot(1).Id=="1","original device capacity");
            }
            finally { Pro22Input.Attached = false; }
            Console.WriteLine("PASS: 22E4 Pro mapping, 8 layers, 9+8 holds, FN, calculator, device isolation and 22 LEDs.");
        }
    }
}
