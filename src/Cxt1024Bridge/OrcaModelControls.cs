using System;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

namespace Cxt1024Bridge
{
    internal static partial class OrcaDesktop
    {
        private static readonly string[] EffortNames = { "推理强度", "Reasoning effort" };

        internal static void BranchLast(IntPtr window)
        {
            if (NativeMethods.GetForegroundWindow() != window || window != Window()) return;
            var regions = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants,
                Named(ControlType.Group, "对话", "Conversation"));
            if (regions.Count != 1) return;
            var buttons = regions[0].FindAll(TreeScope.Descendants,
                Named(ControlType.Button, "从此回复创建分支", "Branch from this response", "Branch from this reply"));
            if (buttons.Count == 0) return;
            var last = buttons[buttons.Count - 1];
            if (!last.Current.IsOffscreen) Invoke(last, window);
        }

        // Only the chat's GPT effort picker, never the adjacent permission button.
        internal static bool ModelLabel(string label, out bool astra)
        {
            astra = false;
            if (string.IsNullOrEmpty(label) || !label.StartsWith("GPT-6", StringComparison.OrdinalIgnoreCase) ||
                !label.EndsWith(", Codex", StringComparison.OrdinalIgnoreCase)) return false;
            astra = label.IndexOf("-Astra ", StringComparison.OrdinalIgnoreCase) > 0;
            return astra || label.IndexOf("-Sol ", StringComparison.OrdinalIgnoreCase) > 0;
        }

        private static AutomationElement Selector(AutomationElement root)
        {
            bool ignored;
            var candidates = root.FindAll(TreeScope.Descendants, Kind(ControlType.Button)).Cast<AutomationElement>()
                .Where(b => ModelLabel(b.Current.Name, out ignored) && b.Current.IsEnabled && !b.Current.IsOffscreen).Take(2).ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }

        private static AutomationElement Slider(AutomationElement root)
        {
            var found = root.FindAll(TreeScope.Descendants, Named(ControlType.Slider, EffortNames));
            return found.Count == 1 && found[0].Current.IsEnabled && !found[0].Current.IsOffscreen ? found[0] : null;
        }

        private static RangeValuePattern Range(AutomationElement slider)
        {
            object pattern;
            if (slider == null || !slider.TryGetCurrentPattern(RangeValuePattern.Pattern, out pattern)) return null;
            var range = (RangeValuePattern)pattern;
            var info = range.Current;
            return !info.IsReadOnly && info.Minimum == 0 && (info.Maximum == 5 || info.Maximum == 6) ? range : null;
        }

        internal static int DesiredEffort(bool astra, int current, int encoder, EncoderGesture gesture, out bool nextAstra)
        {
            nextAstra = true;
            if (gesture == EncoderGesture.Press) return encoder == 1 ? 5 : 2;
            var adjustment = new ReasoningAdjustment();
            adjustment.Add(gesture == EncoderGesture.Clockwise);
            int target = adjustment.Target(astra, current);
            if (target < 0) return -1;
            nextAstra = target >= ReasoningAdjustment.AstraOffset;
            return target % ReasoningAdjustment.AstraOffset;
        }

        private static AutomationElement AwaitSlider(AutomationElement root, Func<bool> valid)
        {
            for (int i = 0; i < 8 && valid(); i++)
            {
                Thread.Sleep(45);
                var slider = Slider(root);
                if (slider != null) return slider;
            }
            return null;
        }

        private static bool ChangeFamily(AutomationElement root, IntPtr window, bool astra, Func<bool> valid)
        {
            string preferred = astra ? "GPT-6.3-Astra" : "GPT-6.2-Sol";
            var options = root.FindAll(TreeScope.Descendants, Named(ControlType.ListItem, preferred));
            if (options.Count != 1 || !options[0].Current.IsEnabled || !valid()) return false;
            object pattern;
            if (options[0].TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern))
                ((SelectionItemPattern)pattern).Select();
            else if (options[0].TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                ((InvokePattern)pattern).Invoke();
            else return false;
            for (int i = 0; i < 6 && valid(); i++)
            {
                Thread.Sleep(75);
                var selected = Selector(root);
                if (selected == null || !selected.Current.Name.StartsWith(preferred + " ", StringComparison.OrdinalIgnoreCase)) continue;
                if (Slider(root) == null && (!valid() || !Invoke(selected, window))) return false;
                return AwaitSlider(root, valid) != null;
            }
            return false;
        }

        internal static bool AdjustModel(IntPtr window, int encoder, EncoderGesture gesture, Func<bool> valid)
        {
            if (!valid() || window != Window()) return false;
            var root = AutomationElement.FromHandle(window);
            if (Slider(root) != null) return false;
            var selector = Selector(root);
            bool astra;
            if (selector == null || !ModelLabel(selector.Current.Name, out astra) || !valid() || !Invoke(selector, window)) return false;
            try
            {
                var range = Range(AwaitSlider(root, valid));
                if (range == null || !valid()) return false;
                bool nextAstra;
                int wanted = DesiredEffort(astra, (int)range.Current.Value, encoder, gesture, out nextAstra);
                if (wanted < 0 || wanted > 5) return false;
                if (astra != nextAstra)
                {
                    if (!ChangeFamily(root, window, nextAstra, valid)) return false;
                    range = Range(Slider(root));
                }
                if (range == null || !valid()) return false;
                if ((int)range.Current.Value != wanted)
                {
                    range.SetValue(wanted);
                    Thread.Sleep(100);
                }
                range = Range(Slider(root));
                if (range == null || (int)range.Current.Value != wanted || !valid()) return false;
                if (gesture == EncoderGesture.Press)
                {
                    var fast = root.FindAll(TreeScope.Descendants, Named(ControlType.Button, "Fast"));
                    object toggle;
                    if (fast.Count != 1 || !fast[0].Current.IsEnabled ||
                        !fast[0].TryGetCurrentPattern(TogglePattern.Pattern, out toggle)) return false;
                    var speed = (TogglePattern)toggle;
                    ToggleState desired = encoder == 1 ? ToggleState.On : ToggleState.Off;
                    if (speed.Current.ToggleState != desired)
                    {
                        if (!valid() || speed.Current.ToggleState == ToggleState.Indeterminate) return false;
                        speed.Toggle();
                        Thread.Sleep(100);
                        if (speed.Current.ToggleState != desired) return false;
                    }
                }
                return valid();
            }
            finally
            {
                // Never dismiss a dialog or auto-confirm a permission change.
                if (valid() && Slider(root) != null && valid()) InputSender.Tap(Vk.Escape);
            }
        }
    }
}
