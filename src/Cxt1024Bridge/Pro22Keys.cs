using System;

namespace Cxt1024Bridge
{
    // Numbers below are HID Button usages in physical reading order (one-based).
    // The 22nd switch is ordinary hardware Enter. It never goes through this class.
    internal sealed class Pro22Keys
    {
        internal const int Num = 3, Fn = 17, Hold = 650;
        internal static readonly int[] Digit = { -1,-1,-1,-1,-1,-1,-1,-1, 7,8,9,-1,-1,4,5,6,-1,-1,1,2,3,0 };
        internal static readonly int[] Session = { 0,1,2,0,0,0,3,4,0,0,0,5,6,0,0,0,7,8,0,0,0,0 };
        internal static readonly int[] Legacy = { 0,0,0,0,4,8,0,0,1,2,3,0,0,5,6,7,0,0,9,10,11,12 };
        internal static readonly string[] Calculator = { "", "+", "-", "=", "Tab", "(", ")", "Back", "." };
        private readonly long[] _at = new long[22];
        private readonly bool[] _used = new bool[22];
        private readonly Action<string, int> _fire;
        private int _down;
        internal bool Numeric { get; private set; }
        internal bool Holding { get { return _down != 0; } }
        internal Pro22Keys(Action<string, int> fire) { _fire = fire; }

        // Keep already held buttons quarantined across an app/layer change.
        internal void Cancel()
        {
            for (int i = 1; i <= 21; i++) _used[i] = true;
        }

        internal void Update(int mask, long now, int layer)
        {
            int old = _down, fresh = mask & ~old;
            for (int i = 1; i <= 21; i++)
            {
                int bit = 1 << i;
                if ((old & bit) == 0 || _used[i]) continue;
                int slot = Session[i], digit = Digit[i];
                if (now - _at[i] >= Hold && (slot != 0 || (!Numeric && digit > 0)))
                {
                    _used[i] = true;
                    _fire(slot != 0 ? "tmux" : "focus", slot != 0 ? slot : digit);
                }
                else if ((mask & bit) == 0)
                {
                    _used[i] = true;
                    Tap(i, layer);
                }
            }
            _down = mask;
            if ((fresh & (1 << Num)) != 0)
            {
                Cancel();
                Numeric = !Numeric;
                _fire("num", Numeric ? 1 : 0);
                return;
            }
            for (int i = 1; i <= 21; i++)
            {
                if ((fresh & (1 << i)) == 0) continue;
                _at[i] = now;
                _used[i] = false;
            }
            for (int i = 1; i <= 21; i++)
            {
                if ((fresh & (1 << i)) == 0 || i == Fn) continue;
                if (!Numeric && (mask & (1 << Fn)) != 0)
                {
                    bool first = !_used[Fn] && now - _at[Fn] < Hold;
                    _used[i] = _used[Fn] = true;
                    if (first)
                    {
                        if (Digit[i] > 0) _fire("taskbar", Digit[i]);
                        else if (i == 1 || i == 2) _fire("taskbar", 9 + i);
                        // No action for FN + *, / or 0. Both keys are consumed above.
                    }
                    continue;
                }
                if (Numeric && Session[i] == 0)
                {
                    // Resolve any rolled-over operator before the following digit.
                    for (int j = 1; j <= 21; j++)
                        if ((old & mask & (1 << j)) != 0 && !_used[j] && Session[j] > 0)
                        {
                            _used[j] = true;
                            Tap(j, layer);
                        }
                    _used[i] = true;
                    _fire("number", i);
                }
            }
        }

        internal static string Character(int i)
        {
            if (Session[i] > 0) return Calculator[Session[i]];
            return i == 4 ? "*" : i == 5 ? "/" : Digit[i] >= 0 ? Digit[i].ToString() : "";
        }

        internal static DesktopShortcut ClipboardShortcut(int layer, int slot, string process)
        {
            const DesktopShortcutModifiers ctrl = DesktopShortcutModifiers.Control;
            const DesktopShortcutModifiers ctrlAlt = ctrl | DesktopShortcutModifiers.Alt;
            if (slot == 1) return new DesktopShortcut(Vk.C, ctrlAlt, false, "PixPin screenshot");
            if (slot != 2) return null;
            // PixPin can take foreground during capture. Never stack a pin on the overlay.
            if (string.Equals(process, "PixPin", StringComparison.OrdinalIgnoreCase)) return null;
            return layer == 1 ? new DesktopShortcut(Vk.V, ctrl, false, "Paste at current focus")
                              : new DesktopShortcut(Vk.V, ctrlAlt, false, "PixPin pin");
        }

        private void Tap(int i, int layer)
        {
            if (Numeric) { _fire("number", i); return; }
            if (Session[i] != 0)
            {
                if (layer == 1 && i == 6) _fire("codex", 4);
                else if (layer == 1 && i == 7) _fire("sideChat", 0);
                else if (layer == 1 && i == 11) _fire("codex", 11);
                else if (layer == 1 && i == 12) _fire("codex", 10); // PGU: right split, same as /
                else if (layer == 1 && i == 16) _fire("codex", 9);  // ALT: left sidebar, same as *
                else if (i != Fn) _fire("left", Session[i]);
                return;
            }
            if (layer != 1) _fire("mapped", Legacy[i]);
            else if (Digit[i] > 0) _fire("task", Digit[i]);
            else _fire("codex", i == 4 ? 9 : i == 5 ? 10 : 12);
        }
    }

    internal sealed partial class ActionEngine
    {
        internal void Pro22Action(string kind, int value, int layer, IntPtr window, long generation)
        {
            if (kind == "taskbar") { LaunchTaskbarSlot(value, window, generation); return; }
            if (kind == "tmux") { FocusTerminalSlot(value, window, generation); return; }
            if (kind == "mapped") { Button(layer, value, false, window, generation); return; }
            if (kind == "number")
            {
                // Immediate input preserves ordering with hardware Enter. No host NumLock or IME toggle.
                if (NativeMethods.GetForegroundWindow() != window || _layers.ContextGeneration != generation) return;
                string valueText = Pro22Keys.Character(value);
                if (valueText == "Back") InputSender.Tap(Vk.Back);
                else if (valueText == "Tab") InputSender.Tap(Vk.Tab);
                else if (valueText.Length == 1) InputSender.TypeText(valueText);
                return;
            }
            double deadline = WindowsControllerClock.Now + 0.5;
            EnqueueForContext(window, generation, delegate
            {
                if (kind == "task") SwitchTask(value);
                else if (kind == "focus") FocusTask(value);
                else if (kind == "codex") ChatGptButton(value, window, InputContextGuard(window, generation));
                else if (kind == "sideChat")
                    _chatGpt.OpenSideChat(InputContextGuard(window, generation));
                else if (kind == "left")
                {
                    switch (value)
                    {
                        case 1:
                        case 2:
                            // Do not turn plain paste into a global hotkey if a modifier is held.
                            if (value == 2 && layer == 1 && (!InputSender.WaitForKeyRelease(Vk.Alt, 80) ||
                                !InputSender.WaitForKeyRelease(Vk.Shift, 0))) return;
                            ExecuteDesktopShortcut(layer, Pro22Keys.ClipboardShortcut(layer, value,
                                ForegroundResolver.Capture().ProcessName), window, generation, deadline);
                            break;
                        case 3: InputSender.Tap(Vk.End); break;
                        case 4: InputSender.Tap(Vk.PageDown); break;
                        case 5: InputSender.Tap(Vk.Home); break;
                        case 6: InputSender.Tap(Vk.PageUp); break;
                        case 7: InputSender.Chord(Vk.Tab, Vk.LeftAlt); break;
                    }
                }
            });
        }
    }
}
