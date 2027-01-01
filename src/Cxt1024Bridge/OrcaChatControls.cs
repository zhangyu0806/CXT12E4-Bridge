using System;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

namespace Cxt1024Bridge
{
    internal static partial class OrcaDesktop
    {
        private static AutomationElement ChatPane(AutomationElement root)
        {
            var regions = root.FindAll(TreeScope.Descendants, Named(ControlType.Group, "对话", "Conversation"))
                .Cast<AutomationElement>().Where(e => !e.Current.IsOffscreen).Take(2).ToArray();
            if (regions.Length != 1) return null;
            var pane = TreeWalker.ControlViewWalker.GetParent(regions[0]);
            return pane != null && (pane.Current.ClassName ?? "").Split(' ').Contains("native-chat-appearance") ? pane : null;
        }

        internal static bool ScrollToEnd(IntPtr window)
        {
            var conversation = K4Scroll.OrcaConversation(window);
            object pattern;
            if (conversation == null || !conversation.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern) ||
                NativeMethods.GetForegroundWindow() != window) return false;
            var scroll = (ScrollPattern)pattern;
            if (scroll.Current.VerticallyScrollable)
                scroll.SetScrollPercent(ScrollPattern.NoScroll, 100);
            return true;
        }

        internal static bool SplitChat(IntPtr window)
        {
            if (window == IntPtr.Zero || window != Window() || NativeMethods.GetForegroundWindow() != window) return false;
            var pane = ChatPane(AutomationElement.FromHandle(window));
            if (pane == null) return false;
            // Orca presents one split direction according to its pane layout.
            var buttons = pane.FindAll(TreeScope.Children, Named(ControlType.Button, "向右拆分", "Split right"));
            if (buttons.Count == 0) buttons = pane.FindAll(TreeScope.Children, Named(ControlType.Button, "向下拆分", "Split down"));
            return buttons.Count == 1 && !buttons[0].Current.IsOffscreen && Invoke(buttons[0], window);
        }

        private static ExpandCollapsePattern ClosedPicker(AutomationElement button)
        {
            object pattern;
            if (button == null || !button.Current.IsEnabled || button.Current.IsOffscreen ||
                !button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern)) return null;
            var menu = (ExpandCollapsePattern)pattern;
            return menu.Current.ExpandCollapseState == ExpandCollapseState.Collapsed ? menu : null;
        }

        private static void ClosePicker(ExpandCollapsePattern menu, Func<bool> valid)
        {
            try
            {
                if (menu != null && valid() && menu.Current.ExpandCollapseState == ExpandCollapseState.Expanded)
                    menu.Collapse();
            }
            catch (ElementNotAvailableException) { /* Already unmounted. */ }
        }

        private static readonly string[] NewTabLabels = { "新标签页", "New tab", "New Tab" };

        internal static bool NewChat(IntPtr window, Func<bool> valid)
        {
            if (!valid() || window != Window()) return false;
            var root = AutomationElement.FromHandle(window);
            var direct = root.FindAll(TreeScope.Descendants, Named(ControlType.Button, "新对话", "New conversation", "New chat"));
            if (direct.Count != 0) return direct.Count == 1 && valid() && Invoke(direct[0], window);
            var selector = Selector(root);
            string agent = selector == null ? null : Provider(selector.Current.Name);
            if (agent == null) return false;
            var buttons = root.FindAll(TreeScope.Descendants, Named(ControlType.Button, NewTabLabels));
            var menu = buttons.Count == 1 ? ClosedPicker(buttons[0]) : null;
            if (menu == null || !valid()) return false;
            menu.Expand();
            try
            {
                for (int i = 0; i < 10 && valid(); i++)
                {
                    Thread.Sleep(40);
                    var popups = root.FindAll(TreeScope.Descendants, Named(ControlType.Menu, NewTabLabels));
                    if (popups.Count != 1) continue;
                    var items = popups[0].FindAll(TreeScope.Descendants, Named(ControlType.Button, agent));
                    if (items.Count == 1 && !items[0].Current.IsOffscreen && valid() &&
                        menu.Current.ExpandCollapseState == ExpandCollapseState.Expanded)
                        return Invoke(items[0], window);
                }
                return false;
            }
            finally { ClosePicker(menu, valid); }
        }
    }
}
