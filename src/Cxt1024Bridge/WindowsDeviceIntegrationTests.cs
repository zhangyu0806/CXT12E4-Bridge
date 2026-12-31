using System;
using System.Collections.Generic;

namespace Cxt1024Bridge
{
    internal static class WindowsDeviceIntegrationTests
    {
        internal static void Run()
        {
            int count = 0;
            Action<bool, string> check = delegate(bool condition, string name)
            { count++; if (!condition) throw new InvalidOperationException("Device integration: " + name); };
            check(BridgeUi.ScaleFor(3840,2160,96) == 2 && BridgeUi.ScaleFor(3840,2160,192) == 2 &&
                BridgeUi.ScaleFor(1920,1080,96) == 1 && BridgeUi.ScaleFor(1920,1080,144) == 1.5f, "4K and Windows DPI not multiplied");
            check(KeyboardModels.Model("HID#vid_5754&pid_12e4&mi_00") == 2 && KeyboardModels.Model("VID_5754&PID_C401") == 1 &&
                KeyboardModels.Model("VID_5754&PID_22E4") == 4 && KeyboardModels.Model("VID_9999&PID_12E4") == 0, "identify models by USB");
            check(KeyboardModels.Select(2,"",false) == "pro12" && KeyboardModels.Select(1,"",false) == "keyboard" &&
                KeyboardModels.Select(7,"",true) == "pro22" && KeyboardModels.Select(7,"",false) == "pro12" &&
                KeyboardModels.Select(7,"keyboard",false) == "keyboard" && KeyboardModels.Select(7,"pro12",true) == "pro12" &&
                KeyboardModels.Select(4,"keyboard",true) == "pro22", "route shared key sets and ignore absent preferences");
            var taps = new HashSet<string>();
            var keys = new Pro22Keys(delegate {}) { WorkTap = usage => taps.Add(Pro22Keys.ControlId(usage)) };
            for (int usage = 1; usage <= 21; usage++)
            {
                if (usage == Pro22Keys.Num) continue;
                keys.Update(1 << usage, usage * 100, 1); keys.Update(0, usage * 100 + 20, 1);
            }
            check(taps.Count == 19 && !taps.Contains(null) && taps.Contains("left.7") && taps.Contains("button.12") &&
                Pro22Keys.ControlId(Pro22Keys.Fn) == null && Pro22Keys.ControlId(Pro22Keys.Num) == null, "22E4 taps exclude FN and NUM");
            string first = "10\t/dev/pts/1\t$1\t%7\t@3", second = "20\t/dev/pts/2\t$2\t%8\t@4";
            var one = TmuxSessionClient.ResolveUniqueClientTarget(new[] { first }, null);
            check(one.PaneId == "%7", "one client is exact");
            bool rejected = false;
            try { TmuxSessionClient.ResolveUniqueClientTarget(new[] { first, second }, null); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected, "ordinary actions reject ambiguous terminal clients");
            check(TmuxSessionClient.ResolveUniqueClientTarget(new[] { first, second }, "/dev/pts/1").PaneId == "%7", "explicit client wins over activity");
            rejected = false;
            try { TmuxSessionClient.ResolveUniqueClientTarget(new[] { first }, "/dev/pts/missing"); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected, "missing explicit client does not fall back");
            foreach (string direction in new[] { "left", "right", "up", "down" })
            {
                int action; check(ActionEngine.TryControllerTmuxAction("tmux.pane." + direction, out action), "pane action resolves");
                IList<string> command = TmuxSessionClient.BuildActiveActionArguments((TerminalTmuxAction)action, one);
                check(command[0] == "select-pane" && command[3] == "%7", "direction targets original pane");
            }
            foreach (string direction in new[] { "previous", "next" })
            {
                int action; check(ActionEngine.TryControllerTmuxAction("tmux.session." + direction, out action), "session action resolves");
                IList<string> command = TmuxSessionClient.BuildActiveActionArguments((TerminalTmuxAction)action, one);
                check(command[0] == "switch-client" && command[2] == "/dev/pts/1", "cycle only existing sessions on explicit client");
            }
            int key;
            check(!ActionEngine.TryNamedKey("key.command", out key), "unknown key is rejected");
            check(ActionEngine.TryNamedKey("key.enter", out key) && key == Vk.Enter, "Enter maps to native key");
            check(!ActionEngine.TryControllerTmuxAction("tmux.new-session", out key), "no implicit session creation action");
            var layers = new LayerManager();
            layers.ObserveForeground(new ForegroundInfo { Window = new IntPtr(100), ProcessId = 20, AutomaticLayer = 3 });
            long before = layers.ContextGeneration; layers.InvalidateInputContext();
            check(layers.ContextGeneration > before && layers.CurrentLayer == 3, "helper boundary invalidates queued work without changing layer");
            double now = 0.49;
            check(!ActionEngine.PrepareTimedShortcut(0.5, delegate { now += 0.1; return true; }, delegate { return true; }, delegate { return now; }), "marker wait cannot outlive input deadline");
            now = 0.1;
            check(ActionEngine.PrepareTimedShortcut(0.5, delegate { now += 0.1; return true; }, delegate { return true; }, delegate { return now; }), "fresh action survives marker release");
            check(!ActionEngine.PrepareTimedShortcut(0.5, delegate { return false; }, delegate { return true; }, delegate { return now; }), "held marker blocks shortcut");
            check(!ActionEngine.PrepareTimedShortcut(0.5, delegate { return true; }, delegate { return false; }, delegate { return now; }), "changed context blocks shortcut");
            Console.WriteLine("PASS " + count + " Windows device integration checks (no desktop input)");
        }
    }
}
