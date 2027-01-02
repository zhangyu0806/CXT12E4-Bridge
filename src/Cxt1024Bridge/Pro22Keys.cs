using System;

namespace Cxt1024Bridge
{
    // Numbers below are HID Button usages in physical reading order (one-based).
    // The 22nd switch is ordinary hardware Enter. It never goes through this class.
    internal sealed class Pro22Keys
    {
        internal const int Num = 3, Multiply = 4, Divide = 5, Fn = 17, Hold = 650;
        internal static readonly int[] Digit = { -1,-1,-1,-1,-1,-1,-1,-1, 7,8,9,-1,-1,4,5,6,-1,-1,1,2,3,0 };
        internal static readonly int[] Session = { 0,1,2,0,0,0,3,4,0,0,0,5,6,0,0,0,7,8,0,0,0,0 };
        internal static readonly int[] Legacy = { 0,0,0,0,4,8,0,0,1,2,3,0,0,5,6,7,0,0,9,10,11,12 };
        internal static readonly string[] Calculator = { "", "+", "-", "=", "Tab", "(", ")", "Back", "." };
        private readonly long[] _at = new long[22];
        private readonly bool[] _used = new bool[22];
        private readonly Action<string, int> _fire;
        internal Action<int> WorkTap;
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
                // In Orca mode FN remains a modifier for as long as it is down.
                // In NUM only a short tap types a decimal point.
                if (SessionSource.Orca && i == Fn)
                {
                    if (!Numeric) continue;
                    if (now - _at[i] >= Hold) { _used[i] = true; continue; }
                }
                int slot = Session[i], digit = DigitSlot(i);
                if (now - _at[i] >= Hold && (slot != 0 || (!Numeric && digit > 0)))
                {
                    _used[i] = true;
                    if (SessionSource.Dual && layer == 2 && slot == 0)
                    {
                        // A hold on 0 consumes the tap without creating a new task.
                        if (Digit[i] > 0) _fire("focus", Digit[i]);
                    }
                    else if (SessionSource.Orca)
                        _fire("orca", slot != 0 ? OrcaSlots.FirstBot + slot - 1 : digit);
                    else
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
                    bool active = !_used[Fn] && (SessionSource.Orca || now - _at[Fn] < Hold);
                    _used[i] = true;
                    if (!SessionSource.Orca) _used[Fn] = true;
                    if (active)
                    {
                        if (Digit[i] > 0) _fire("taskbar", Digit[i]);
                        else if (i == 1 || i == 2) _fire("taskbar", 9 + i);
                        else if (SessionSource.Orca && i == Divide) _fire("orca", OrcaSlots.FirstBot + OrcaSlots.BotCount - 1);
                        else if (i == Multiply && CanSwitchLayer(layer)) _fire("orcaLayer", 0);
                        else if (Digit[i] == 0 && ActionEngine.IsOrcaLayer(layer)) _fire("orcaNew", 0);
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

        internal static int DigitSlot(int i)
        {
            return SessionSource.Orca && Digit[i] == 0 ? OrcaSlots.DigitCount : Digit[i];
        }

        internal static bool CanSwitchLayer(int layer)
        {
            return SessionSource.Orca && (layer == 1 || layer == 2);
        }

        internal static bool PlainPaste(int layer)
        {
            return layer == 1 || SessionSource.IsCodex(layer);
        }

        internal static string Character(int i)
        {
            if (Session[i] > 0) return Calculator[Session[i]];
            return i == Multiply ? "*" : i == Divide ? "/" : Digit[i] >= 0 ? Digit[i].ToString() : "";
        }

        internal static DesktopShortcut ClipboardShortcut(int layer, int slot, string process)
        {
            const DesktopShortcutModifiers ctrl = DesktopShortcutModifiers.Control;
            const DesktopShortcutModifiers ctrlAlt = ctrl | DesktopShortcutModifiers.Alt;
            if (slot == 1) return new DesktopShortcut(Vk.C, ctrlAlt, false, "PixPin screenshot");
            if (slot != 2) return null;
            // PixPin can take foreground during capture. Never stack a pin on the overlay.
            if (string.Equals(process, "PixPin", StringComparison.OrdinalIgnoreCase)) return null;
            return PlainPaste(layer) ? new DesktopShortcut(Vk.V, ctrl, false, "Paste at current focus")
                                     : new DesktopShortcut(Vk.V, ctrlAlt, false, "PixPin pin");
        }

        private void Tap(int i, int layer)
        {
            if (Numeric) { _fire("number", i); return; }
            if (i == Fn) return;
            if (WorkTap != null) { WorkTap(i); return; }
            DefaultTap(i, layer, _fire);
        }

        internal static string ControlId(int i)
        {
            if (i < 1 || i > 21 || i == Fn || i == Num) return null;
            return Session[i] != 0 ? "left." + Session[i] : "button." + Legacy[i];
        }

        internal static void DefaultTap(int i, int layer, Action<string,int> _fire)
        {
            if (Session[i] != 0)
            {
                if (ActionEngine.IsOrcaLayer(layer) && Session[i] >= 3 && i != Fn)
                {
                    if (layer == 2) _fire("orcaWorkspace", Session[i]);
                    else if (Session[i] == 3) _fire("orcaNew", 0); // END shares FN + 0.
                    else _fire("orcaLeft", Session[i]);
                }
                else if (SessionSource.Dual && layer == 2 && Session[i] >= 3)
                {
                    switch (Session[i])
                    {
                        case 3: _fire("composer", 0); break;
                        case 4: _fire("sideChat", 0); break;
                        case 5: _fire("codexHistory", -1); break;
                        case 6: _fire("codexHistory", 1); break;
                        case 7: _fire("taskList", 0); break;
                    }
                }
                else if (layer == 1 && i == 6) _fire("codex", 4);
                else if (layer == 1 && i == 7) _fire("sideChat", 0);
                else if (layer == 1 && i == 11) _fire("codex", 11);
                else if (layer == 1 && i == 12) _fire("codex", 10); // PGU: right split, same as /
                else if (layer == 1 && i == 16) _fire("codex", 9);  // ALT: left sidebar, same as *
                else if (i != Fn) _fire("left", Session[i]);
                return;
            }
            if (!SessionSource.IsCodex(layer)) _fire("mapped", Legacy[i]);
            else if (Digit[i] > 0) _fire("task", Digit[i]);
            else _fire("codex", i == 4 ? 9 : i == 5 ? 10 : 12);
        }
    }

    internal sealed partial class ActionEngine
    {
        internal event Action<int, IntPtr, long, double> OrcaLayerRequested;

        // The tray layer manager anchors manual L2 to the originating Orca window.
        internal static bool ToggleOrcaLayer(LayerManager layers, int layer, IntPtr window, long generation)
        {
            var foreground = layers.CurrentForeground;
            if (SessionSource.Dual || !IsOrcaLayer(layer) || layer != layers.CurrentLayer || foreground == null ||
                window == IntPtr.Zero || foreground.AutomaticLayer != 1 ||
                !IsForegroundContextCurrent(window, generation, foreground.Window, layers.ContextGeneration)) return false;
            if (layer == 1) layers.SetManualLayer(2);
            else layers.ReturnToAutomatic();
            return true;
        }

        internal void Pro22Action(string kind, int value, int layer, IntPtr window, long generation)
        {
            if (kind == "taskbar") { LaunchTaskbarSlot(value, window, generation); return; }
            if (kind == "orca") { FocusTerminalSlot(value, window, generation); return; }
            if (kind == "tmux") { FocusTerminalSlot(value, window, generation); return; }
            if (kind == "mapped") { NamedAction("button." + value, layer, window, generation, WindowsControllerClock.Now, "pro22"); return; }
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
            if (kind == "orcaLayer")
            {
                var handler = OrcaLayerRequested;
                if (handler != null && Pro22Keys.CanSwitchLayer(layer)) handler(layer, window, generation, deadline);
                return;
            }
            EnqueueForContext(window, generation, delegate
            {
                if (!CodexWindowCurrent(layer, window)) return;
                if (kind == "orcaNew") OrcaDesktop.NewChat(window, InputContextGuard(window, generation));
                else if (kind == "orcaLeft") OrcaLeft(value, window, generation, deadline);
                else if (kind == "orcaWorkspace") OrcaWorkspaceLeft(value, window, generation, deadline);
                else if (kind == "task") SwitchTask(value);
                else if (kind == "focus") FocusTask(value);
                else if (kind == "codex") ChatGptButton(value, window, InputContextGuard(window, generation));
                else if (kind == "sideChat")
                    _chatGpt.OpenSideChat(InputContextGuard(window, generation));
                else if (kind == "composer") _chatGpt.FocusComposer();
                else if (kind == "codexHistory")
                {
                    var current = InputContextGuard(window, generation);
                    _chatGpt.NavigateHistory(window, value > 0, () => WindowsControllerClock.Now <= deadline && current());
                }
                else if (kind == "taskList")
                {
                    var handler = ProfileChooserRequested;
                    if (handler != null) handler(window, generation, deadline);
                }
                else if (kind == "left")
                {
                    switch (value)
                    {
                        case 1:
                        case 2:
                            // Do not turn plain paste into a global hotkey if a modifier is held.
                            if (value == 2 && Pro22Keys.PlainPaste(layer) && (!InputSender.WaitForKeyRelease(Vk.Alt, 80) ||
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
