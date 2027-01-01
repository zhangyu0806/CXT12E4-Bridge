using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace Cxt1024Bridge
{
    internal static partial class OrcaDesktop
    {
        private static readonly string[] JumpNames = { "跳转到...", "跳转到…", "Jump to...", "Jump to…" };

        private static AutomationElement JumpButton(AutomationElement root)
        {
            var buttons = root.FindAll(TreeScope.Descendants, Named(ControlType.Button,
                "搜索 bots、工作区和浏览器标签页", "Search bots, workspaces, and browser tabs"));
            object pattern;
            return buttons.Count == 1 && buttons[0].Current.IsEnabled && !buttons[0].Current.IsOffscreen &&
                buttons[0].TryGetCurrentPattern(InvokePattern.Pattern, out pattern) ? buttons[0] : null;
        }

        private static AutomationElement JumpDialog(AutomationElement root)
        {
            try
            {
                var windows = root.FindAll(TreeScope.Descendants, Kind(ControlType.Window));
                return windows.Count == 1 && JumpNames.Contains(windows[0].Current.Name) &&
                    !windows[0].Current.IsOffscreen ? windows[0] : null;
            }
            catch (ElementNotAvailableException) { return null; } // Picker unmounted after selection.
        }

        // The searchable open-tab section is separate from Bots, commands,
        // web results and the "create" action. Never select by list position.
        internal static bool JumpLabel(OrcaChat chat, string label)
        {
            if (string.IsNullOrEmpty(label) || string.IsNullOrWhiteSpace(chat.Title) ||
                string.IsNullOrWhiteSpace(chat.Workspace)) return false;
            string workspace = (string.IsNullOrEmpty(chat.Repo) ? "" : chat.Repo + " ") + chat.Workspace;
            if (label.Length <= chat.Title.Length + workspace.Length + 2 ||
                !label.StartsWith(chat.Title + " ", StringComparison.Ordinal) ||
                !label.EndsWith(" " + workspace, StringComparison.Ordinal)) return false;
            // The only text between the exact title and workspace is the
            // relative activity timestamp, never a suffix of another title.
            string age = label.Substring(chat.Title.Length + 1, label.Length - chat.Title.Length - workspace.Length - 2);
            return Regex.IsMatch(age, @"\A(?:刚刚(?:活跃)?|正在活跃|现在活跃|<?\d+\s*(?:秒|分|分钟|小时|天|周|个月|年)前活跃|" +
                @"(?:active )?(?:now|just now|<?\d+\s*(?:s|m|h|d|w|mo|y|seconds?|minutes?|hours?|days?|weeks?|months?|years?) ago)(?: active)?)\z",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        }

        private static AutomationElement JumpEntry(AutomationElement dialog, OrcaChat chat)
        {
            var lists = dialog.FindAll(TreeScope.Descendants, Kind(ControlType.List));
            if (lists.Count != 1) return null;
            AutomationElement found = null;
            bool openTabs = false;
            foreach (AutomationElement item in lists[0].FindAll(TreeScope.Children, Condition.TrueCondition))
            {
                var type = item.Current.ControlType;
                if (type == ControlType.Text)
                {
                    string label = item.Current.Name;
                    openTabs = label == "打开的标签页" || string.Equals(label, "Open tabs", StringComparison.OrdinalIgnoreCase);
                }
                else if (openTabs && type == ControlType.ListItem && JumpLabel(chat, item.Current.Name))
                {
                    if (found != null || !item.Current.IsEnabled || item.Current.IsOffscreen) return null;
                    found = item;
                }
            }
            return found;
        }

        // Orca cannot activate folder: workspaces via its CLI. Use the local
        // Jump picker so sidebar mode and project filters remain untouched.
        private static bool JumpToTab(IntPtr window, OrcaChat chat, OrcaCatalog catalog)
        {
            var root = AutomationElement.FromHandle(window);
            var button = JumpButton(root);
            Func<bool> valid = () => NativeMethods.GetForegroundWindow() == window;
            if (button == null || !valid() || !catalog.CanJump(chat, true)) return false;
            if (Active(window, chat)) return valid();
            if (root.FindFirst(TreeScope.Descendants, Kind(ControlType.Window)) != null ||
                !valid() || !Invoke(button, window)) return false;
            AutomationElement dialog = null;
            ValuePattern input = null;
            try
            {
                for (int i = 0; i < 15 && valid(); i++)
                {
                    Thread.Sleep(40);
                    dialog = JumpDialog(root);
                    if (dialog == null) continue;
                    var boxes = dialog.FindAll(TreeScope.Descendants, Named(ControlType.ComboBox, JumpNames));
                    object pattern;
                    if (boxes.Count > 1) return false;
                    if (boxes.Count != 1 || !boxes[0].Current.IsEnabled || boxes[0].Current.IsOffscreen ||
                        !boxes[0].TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) continue;
                    input = (ValuePattern)pattern;
                    break;
                }
                if (input == null || input.Current.IsReadOnly || input.Current.Value != "" || !valid()) return false;
                input.SetValue(chat.Title);
                for (int i = 0; i < 20 && valid(); i++)
                {
                    Thread.Sleep(40);
                    if (i < 3 && input.Current.Value == "") continue;
                    if (input.Current.Value != chat.Title) return false;
                    AutomationElement target;
                    try
                    {
                        if (JumpEntry(dialog, chat) == null) continue;
                        // Query results can rebuild while the CLI rechecks the
                        // identity. Resolve the row again just before invoking it.
                        if (!catalog.CanJump(chat, true) || !valid() || input.Current.Value != chat.Title) return false;
                        target = JumpEntry(dialog, chat);
                        if (target == null) continue;
                    }
                    catch (ElementNotAvailableException) { continue; }
                    if (!Invoke(target, window)) return false;
                    for (int j = 0; j < 10 && valid(); ++j)
                    {
                        Thread.Sleep(40);
                        if (JumpDialog(root) == null) return valid();
                    }
                    return false;
                }
                return false;
            }
            finally
            {
                // UIA Window.Close is unsupported by this embedded dialog.
                // Cancel only our own picker while its query is still intact.
                try
                {
                    var current = dialog != null && valid() ? JumpDialog(root) : null;
                    if (current != null && Automation.Compare(current, dialog) && input != null &&
                        (input.Current.Value == chat.Title || input.Current.Value == "") && valid())
                        InputSender.Tap(Vk.Escape);
                }
                catch (ElementNotAvailableException) { }
            }
        }
    }
}
