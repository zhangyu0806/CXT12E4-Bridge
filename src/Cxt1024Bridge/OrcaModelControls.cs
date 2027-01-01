using System;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

namespace Cxt1024Bridge
{
    internal static partial class OrcaDesktop
    {
        private static readonly string[] EffortNames = { "推理强度", "Reasoning effort", "Thinking effort", "思考强度" };
        private static readonly string[] FastNames = { "Fast", "快速" };

        internal static void BranchLast(IntPtr window)
        {
            if (NativeMethods.GetForegroundWindow() != window || window != Window()) return;
            var region = K4Scroll.OrcaConversation(window);
            if (region == null) return;
            var buttons = region.FindAll(TreeScope.Descendants,
                Named(ControlType.Button, "从此回复创建分支", "Branch from this response", "Branch from this reply"));
            if (buttons.Count == 0) return;
            var last = buttons[buttons.Count - 1];
            if (!last.Current.IsOffscreen) Invoke(last, window);
        }

        // Only the model button is a direct child of the native composer with
        // a provider suffix. Do not scan buttons inside messages or settings.
        internal static string Provider(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            int split = label.LastIndexOf(", ", StringComparison.Ordinal);
            if (split <= 0) return null;
            string agent = label.Substring(split + 2);
            string[] supported = { "Codex", "Claude", "Antigravity", "Grok", "OpenCode 2", "Pi",
                "DeepSeek Harness", "Kiro", "CodeBuddy", "Gemini", "OpenCode" };
            return supported.FirstOrDefault(p => string.Equals(p, agent, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool ModelLabel(string label, out bool astra)
        {
            astra = false;
            if (Provider(label) != "Codex") return false;
            astra = label.StartsWith("GPT-6.3-Astra ", StringComparison.OrdinalIgnoreCase);
            return astra || label.StartsWith("GPT-6.2-Sol ", StringComparison.OrdinalIgnoreCase);
        }

        private static AutomationElement Selector(AutomationElement root)
        {
            var pane = ChatPane(root);
            if (pane == null) return null;
            var candidates = pane.FindAll(TreeScope.Children, Kind(ControlType.Button)).Cast<AutomationElement>()
                .Where(b => Provider(b.Current.Name) != null && b.Current.IsEnabled && !b.Current.IsOffscreen).Take(2).ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }

        private static AutomationElement ModelPopup(AutomationElement root, string agent)
        {
            var popups = root.FindAll(TreeScope.Descendants, Kind(ControlType.Window));
            if (popups.Count != 1 || popups[0].Current.IsOffscreen) return null;
            var tabs = popups[0].FindAll(TreeScope.Descendants, Named(ControlType.TabItem, agent));
            return tabs.Count == 1 && Selected(tabs[0]) ? popups[0] : null;
        }

        private static AutomationElement Slider(AutomationElement popup)
        {
            if (popup == null) return null;
            var found = popup.FindAll(TreeScope.Descendants, Named(ControlType.Slider, EffortNames));
            return found.Count == 1 && found[0].Current.IsEnabled && !found[0].Current.IsOffscreen ? found[0] : null;
        }

        private static AutomationElement WaitPicker(AutomationElement root, string agent, Func<bool> valid)
        {
            for (int i = 0; i < 14 && valid(); ++i)
            {
                Thread.Sleep(35);
                try
                {
                    var popup = ModelPopup(root, agent);
                    int level, maximum;
                    string caption;
                    if (ReadLevel(Slider(popup), out level, out maximum, out caption)) return popup;
                }
                catch (ElementNotAvailableException) { /* Provider controls are being remounted. */ }
            }
            return null;
        }

        private static bool ReadLevel(AutomationElement slider, out int level, out int maximum, out string caption)
        {
            level = maximum = -1;
            caption = "";
            object pattern;
            if (slider == null || !slider.TryGetCurrentPattern(RangeValuePattern.Pattern, out pattern)) return false;
            var range = ((RangeValuePattern)pattern).Current;
            if (range.IsReadOnly || range.Minimum != 0 || range.Maximum < 1 || range.Maximum > 12 ||
                range.Value < 0 || range.Value > range.Maximum || range.Maximum != (int)range.Maximum ||
                range.Value != (int)range.Value) return false;
            level = (int)range.Value;
            maximum = (int)range.Maximum;
            if (slider.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
                caption = ((ValuePattern)pattern).Current.Value ?? "";
            return true;
        }

        // Preserve the original two-model Codex ladder. All other models stay
        // within their own range. Ultra is a press preset, never Persistent.
        internal static int DesiredEffort(bool astra, int current, int encoder, EncoderGesture gesture, out bool nextAstra, int steps = 1)
        {
            nextAstra = true;
            if (gesture == EncoderGesture.Press) return encoder == 1 ? 5 : 2;
            var adjustment = new ReasoningAdjustment();
            for (int i = 0; i < steps; ++i) adjustment.Add(gesture == EncoderGesture.Clockwise);
            int target = adjustment.Target(astra, current);
            if (target < 0) return -1;
            nextAstra = target >= ReasoningAdjustment.AstraOffset;
            return target % ReasoningAdjustment.AstraOffset;
        }

        internal static int LocalEffort(int current, int maximum, int encoder, EncoderGesture gesture, int steps)
        {
            if (maximum < 1 || maximum > 12 || current < 0 || current > maximum || steps < 1 || steps > 24) return -1;
            if (gesture == EncoderGesture.Press) return encoder == 1 ? maximum : Math.Min(2, maximum);
            return Math.Max(0, Math.Min(maximum, current + (gesture == EncoderGesture.Clockwise ? steps : -steps)));
        }

        internal static int HighDirection(string label, int current, int maximum)
        {
            switch ((label ?? "").Trim().ToLowerInvariant())
            {
                case "high": case "高": case "深度": return 0;
                case "extra high": case "xhigh": case "max": case "ultra":
                case "超高": case "极致": case "最高": return -1;
                case "default": case "默认": case "low": case "低": case "medium": case "中":
                    return current < maximum ? 1 : 0;
                default: return Math.Sign(Math.Min(2, Math.Max(0, maximum - 1)) - current);
            }
        }

        // Electron's RangeValue.SetValue can return success without changing
        // Orca's controlled slider. Drive only the focused slider, reading the
        // actual value after each detent. Some providers begin at "Default"
        // and expose their real numeric scale only after the first arrow.
        private static bool MoveSlider(AutomationElement slider, int wanted, bool highest, bool high, Func<bool> valid)
        {
            int level, max;
            string label;
            if (!ReadLevel(slider, out level, out max, out label) || wanted < 0 || wanted > max) return false;
            int previousDirection = 0;
            for (int i = 0; i < 15 && valid(); ++i)
            {
                if (highest) wanted = max;
                int direction = high ? HighDirection(label, level, max) : Math.Sign(wanted - level);
                // A provider can go directly from Medium to Max. Keep Medium.
                if (direction == 0 || (high && previousDirection < 0 && direction > 0)) return true;
                if (direction < 0 && level == 0) return false;
                if (!slider.Current.HasKeyboardFocus)
                {
                    slider.SetFocus();
                    for (int j = 0; j < 6 && !slider.Current.HasKeyboardFocus; ++j) Thread.Sleep(15);
                }
                if (!valid() || !slider.Current.HasKeyboardFocus || !InputSender.WaitForKeyRelease(Vk.Control, 80) ||
                    !InputSender.WaitForKeyRelease(Vk.Alt, 0) || !InputSender.WaitForKeyRelease(Vk.Shift, 0) ||
                    !slider.Current.HasKeyboardFocus || !valid()) return false;
                int before = level;
                string old = label;
                previousDirection = direction;
                InputSender.Tap(direction > 0 ? Vk.Right : Vk.Left);
                // Orca temporarily marks the slider read-only while committing
                // an edit. Wait for it to unlock before sending another key.
                bool changed = false;
                for (int j = 0; j < 28; ++j)
                {
                    Thread.Sleep(20);
                    if (!valid()) return false;
                    if (ReadLevel(slider, out level, out max, out label) &&
                        (level != before || label != old)) { changed = true; break; }
                }
                if (!changed) return false;
                if (level == before && (old == "默认" || old == "Default") && !highest && !high) wanted--;
            }
            return false;
        }

        private static bool SetSpeed(AutomationElement popup, bool fast, Func<bool> valid)
        {
            var buttons = popup.FindAll(TreeScope.Descendants, Named(ControlType.Button, FastNames));
            if (buttons.Count == 0) return true;
            object pattern;
            if (buttons.Count != 1) return false;
            if (!buttons[0].Current.IsEnabled || buttons[0].Current.IsOffscreen) return true;
            if (!buttons[0].TryGetCurrentPattern(TogglePattern.Pattern, out pattern)) return false;
            var speed = (TogglePattern)pattern;
            var wanted = fast ? ToggleState.On : ToggleState.Off;
            if (speed.Current.ToggleState == wanted) return true;
            if (!valid() || speed.Current.ToggleState == ToggleState.Indeterminate) return false;
            speed.Toggle();
            for (int i = 0; i < 10 && valid(); ++i)
            {
                Thread.Sleep(30);
                if (speed.Current.ToggleState == wanted) return true;
            }
            return false;
        }

        private static bool ChangeFamily(AutomationElement root, AutomationElement popup, IntPtr window, bool astra,
            Func<bool> valid, ref ExpandCollapsePattern menu)
        {
            string target = astra ? "GPT-6.3-Astra" : "GPT-6.2-Sol";
            var items = popup.FindAll(TreeScope.Descendants, Named(ControlType.ListItem, target));
            if (items.Count != 1 || items[0].Current.IsOffscreen || !valid() || !Invoke(items[0], window)) return false;
            // The previous popup sometimes remains mounted without an effort
            // control after a family change. Reopen the verified new picker.
            Thread.Sleep(100);
            ClosePicker(menu, valid);
            for (int i = 0; i < 12 && valid(); i++)
            {
                Thread.Sleep(50);
                var current = Selector(root);
                bool actual;
                if (current == null || !ModelLabel(current.Current.Name, out actual) || actual != astra) continue;
                var closed = ClosedPicker(current);
                if (closed == null || root.FindFirst(TreeScope.Descendants, Kind(ControlType.Window)) != null) continue;
                if (!valid()) return false;
                menu = closed;
                menu.Expand();
                return true;
            }
            return false;
        }

        internal static bool AdjustModel(IntPtr window, int encoder, EncoderGesture gesture, Func<bool> valid, int steps = 1)
        {
            if (!valid() || window == IntPtr.Zero || window != Window() || steps < 1 || steps > 24 ||
                (encoder != 1 && (encoder != 2 || gesture != EncoderGesture.Press))) return false;
            var root = AutomationElement.FromHandle(window);
            if (root.FindFirst(TreeScope.Descendants, Kind(ControlType.Window)) != null) return false;
            var selector = Selector(root);
            var menu = ClosedPicker(selector);
            if (menu == null || !valid()) return false;
            string label = selector.Current.Name, agent = Provider(label);
            bool astra;
            bool pair = ModelLabel(label, out astra);
            bool press = gesture == EncoderGesture.Press;
            try
            {
                menu.Expand();
                var popup = WaitPicker(root, agent, valid);
                int current, maximum;
                string caption;
                var slider = Slider(popup);
                if (!ReadLevel(slider, out current, out maximum, out caption) || !valid()) return false;
                bool next = astra;
                int wanted = pair ? DesiredEffort(astra, current, encoder, gesture, out next, steps)
                                  : LocalEffort(current, maximum, encoder, gesture, steps);
                if (wanted < 0) return false;
                if (pair && next != astra)
                {
                    if (!ChangeFamily(root, popup, window, next, valid, ref menu)) return false;
                    popup = WaitPicker(root, agent, valid);
                    slider = Slider(popup);
                }
                Func<bool> owned = () => valid() && menu.Current.ExpandCollapseState == ExpandCollapseState.Expanded;
                if (!MoveSlider(slider, wanted, !pair && press && encoder == 1, !pair && press && encoder == 2, owned))
                    return false;
                if (press && !SetSpeed(popup, encoder == 1, owned)) return false;
                return owned();
            }
            catch (ElementNotAvailableException) { return false; }
            catch (InvalidOperationException) { return false; }
            finally
            {
                // Collapse only the picker we expanded. Never send Escape to
                // another dialog, accept a permission request or press Enter.
                ClosePicker(menu, valid);
                // Its window lingers during the exit animation. Let the next
                // queued detent see a closed picker rather than a stale dialog.
                for (int i = 0; i < 12 && valid(); ++i)
                {
                    Thread.Sleep(20);
                    if (root.FindFirst(TreeScope.Descendants, Kind(ControlType.Window)) == null) break;
                }
            }
        }
    }
}
