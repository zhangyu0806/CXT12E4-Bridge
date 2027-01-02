using System;

namespace Cxt1024Bridge
{
    // Use the event's arrival time. Opening a chat can take longer than two taps.
    internal sealed class OrcaTapSequence
    {
        private string _id;
        private double _time;
        private long _generation;

        internal bool Tap(string id, double time, long generation)
        {
            bool focus = id != null && id == _id && generation == _generation &&
                time >= _time && time - _time <= 0.350;
            _id = focus ? null : id;
            _time = time;
            _generation = generation;
            return focus;
        }
    }

    internal sealed partial class ActionEngine
    {
        internal OrcaSessions Orca;
        internal Action OrcaUnavailable;
        private readonly OrcaTapSequence _orcaTap = new OrcaTapSequence();
        // Accessed only on the serialized action dispatcher.
        private string _lastVerifiedOrcaTap;

        private void QueueOrcaTap(int slot, IntPtr window, long generation, double received)
        {
            string id = Orca == null ? null : Orca.Identity(slot);
            if (id == null) return;
            bool focus;
            lock (_orcaTap) focus = _orcaTap.Tap(id, received, generation);
            EnqueueForContext(window, generation, delegate
            {
                if (window != OrcaDesktop.Window() || Orca.Identity(slot) != id ||
                    WindowsControllerClock.Now - received > ActionDispatcher.OrcaTurnLifetimeMilliseconds / 1000.0) return;
                string previous = _lastVerifiedOrcaTap;
                _lastVerifiedOrcaTap = null;
                if (focus && previous == id && Orca.FocusActive(id, window)) return;
                if (!Orca.Open(id, window, focus)) OrcaUnavailable();
                else if (!focus) _lastVerifiedOrcaTap = id;
            });
        }
        // Bridge key order on the 22E4 is 789*, 456/, 1230.
        internal static readonly int[] OrcaSlotsForButton = { 0, 7, 8, 9, 0, 4, 5, 6, 0, 1, 2, 3, OrcaSlots.DigitCount };
        internal static int OrcaKeySlot(string device, int key, bool hold)
        {
            if (key < 1 || key > 12) return 0;
            if (device == "pro12")
                return (WindowsLayerProfiles.Pro12IsBot(key) ? OrcaSlots.FirstBot - 1 : 0) + WindowsLayerProfiles.Pro12Number(key);
            if (!hold) return OrcaSlotsForButton[key];
            // Only the two 12-key models use the keyboard hook for holds.
            // The 22E4 joystick dispatches its own digit and left-bank slots.
            return Math.Max(TaskSlotForKey(key), TerminalSessionSlotForKey(key));
        }
        internal static readonly string[] OrcaButtons = {
            "Orca 对话 7", "Orca 对话 8", "Orca 对话 9", "切换侧边栏", "Orca 对话 4", "Orca 对话 5",
            "Orca 对话 6", "切换右侧边栏", "Orca 对话 1", "Orca 对话 2", "Orca 对话 3", "Orca 对话 10"
        };
        internal static readonly string[] OrcaEncoders = {
            "上一个对话", "对话列表", "下一个对话", "返回", "搜索工作区", "前进",
            "光标前移一词", "聚焦输入框", "光标后移一词", "加速向上滚动", "滚到底部", "加速向下滚动"
        };
        internal static readonly string[] OrcaMainEncoders = {
            "降低推理强度", "最高推理（支持时 Fast）", "提高推理强度", "上一个对话", "高推理（支持时标准速度）", "下一个对话",
            "光标前移一词", "聚焦输入框", "光标后移一词", "加速向上滚动", "滚到底部", "加速向下滚动"
        };

        private void OrcaLeft(int key, IntPtr window, long generation, double deadline)
        {
            if (Orca == null || window != OrcaDesktop.Window() || NativeMethods.GetForegroundWindow() != window) return;
            switch (key)
            {
                case 4: OrcaDesktop.SplitChat(window); break;
                case 5: // HOM, left
                case 6: // PGU, right
                    var current = InputContextGuard(window, generation);
                    OrcaDesktop.AdjacentTab(window, key == 6, () => WindowsControllerClock.Now <= deadline && current());
                    break;
                case 7: OrcaChooser(window, generation); break; // ALT
            }
        }

        private void OrcaMainEncoder(int encoder, EncoderGesture gesture, IntPtr window, long generation, int steps = 1)
        {
            if (Orca == null || window != OrcaDesktop.Window() || NativeMethods.GetForegroundWindow() != window) return;
            if (encoder == 1 || (encoder == 2 && gesture == EncoderGesture.Press))
            {
                long content = _layers.ContentGeneration;
                var active = InputContextGuard(window, generation);
                if (!OrcaDesktop.AdjustModel(window, encoder, gesture, () => active() && content == _layers.ContentGeneration, steps))
                {
                    Logger.Warn("Orca model control unavailable or unverified.");
                    if (OrcaModelUnavailable != null) OrcaModelUnavailable();
                }
            }
            else OrcaEncoder(encoder == 2 ? 1 : encoder, gesture, window, generation, steps);
        }

        internal Action OrcaModelUnavailable;

        private void OrcaChooser(IntPtr window, long generation)
        {
            var handler = ProfileChooserRequested;
            if (handler != null) handler(window, generation, WindowsControllerClock.Now + 0.5);
        }

        private void OrcaButton(int key, IntPtr window, long generation)
        {
            if (Orca == null || window != OrcaDesktop.Window() || NativeMethods.GetForegroundWindow() != window ||
                key < 1 || key > 12) return;
            int slot = OrcaSlotsForButton[key];
            if (slot > 0)
            {
                string id = Orca.Identity(slot);
                if (id != null && !Orca.Open(id, window)) OrcaUnavailable();
                return;
            }
            switch (key)
            {
                case 4: OrcaDesktop.Command(window, "切换侧边栏", "Toggle sidebar"); break;
                case 8: OrcaDesktop.Command(window, "切换右侧边栏", "Toggle right sidebar"); break;
            }
        }

        private void OrcaEncoder(int encoder, EncoderGesture gesture, IntPtr window, long generation, int steps = 1)
        {
            if (Orca == null || window != OrcaDesktop.Window() || NativeMethods.GetForegroundWindow() != window) return;
            bool press = gesture == EncoderGesture.Press;
            bool forward = gesture == EncoderGesture.Clockwise;
            switch (encoder)
            {
                case 1:
                    if (press) OrcaChooser(window, generation);
                    else if (!Orca.Step(forward, window, steps)) OrcaUnavailable();
                    break;
                case 2:
                    if (press) OrcaDesktop.Command(window, "搜索 bots、工作区和浏览器标签页", "Search bots, workspaces, and browser tabs");
                    else if (forward) OrcaDesktop.Command(window, "前进", "Forward");
                    else OrcaDesktop.Command(window, "返回", "Back");
                    break;
                case 3:
                    if (OrcaDesktop.FocusEditor(window) && !press && InputContextGuard(window, generation)())
                        InputSender.Chord(forward ? Vk.Right : Vk.Left, Vk.LeftControl);
                    break;
                case 4:
                    if (press) OrcaDesktop.ScrollToEnd(window);
                    break;
            }
        }
    }
}
