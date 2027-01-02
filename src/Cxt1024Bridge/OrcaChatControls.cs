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
            return ScrollConversationEdge(window, true);
        }

        internal static bool ScrollConversationEdge(IntPtr window, bool end, Func<bool> current = null)
        {
            var conversation = K4Scroll.OrcaConversation(window);
            object pattern;
            if (conversation == null || !conversation.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern) ||
                NativeMethods.GetForegroundWindow() != window) return false;
            var scroll = (ScrollPattern)pattern;
            if (!scroll.Current.VerticallyScrollable) return true;
            double target = end ? 100 : 0;
            // Long chats reflow as the renderer mounts older messages. Retry
            // the absolute edge on this same control, never a global Home/End.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (conversation.Current.IsOffscreen || NativeMethods.GetForegroundWindow() != window ||
                    (current != null && !current())) return false;
                scroll.SetScrollPercent(ScrollPattern.NoScroll, target);
                if (current == null) return true;
                Thread.Sleep(80);
                if (Math.Abs(scroll.Current.VerticalScrollPercent - target) < 0.1) return true;
            }
            return false;
        }

        internal static bool OpenModelMenu(IntPtr window, Func<bool> valid)
        {
            if (!valid() || Window() != window) return false;
            var root = AutomationElement.FromHandle(window);
            if (root.FindFirst(TreeScope.Descendants, Kind(ControlType.Window)) != null) return false;
            var menu = ClosedPicker(Selector(root));
            if (menu == null || !valid()) return false;
            menu.Expand();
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
        private static readonly string[] CloseTabPrefixes = { "关闭选项卡 ", "Close tab ", "关闭标签页 " };

        private static bool TabSelected(AutomationElement tab)
        {
            return (tab.Current.ClassName ?? "").Split(' ').Contains("bg-pill-active-bg") || Selected(tab);
        }

        // One ordering for the keys, the chooser and the lamps, even after a drag.
        internal static int[] TabOrder(double[] centers)
        {
            if (centers == null || centers.Any(x => double.IsNaN(x) || double.IsInfinity(x)) ||
                centers.Distinct().Count() != centers.Length) return new int[0];
            return Enumerable.Range(0, centers.Length).OrderBy(i => centers[i]).ToArray();
        }

        internal static int OffsetTab(int count, int active, int delta)
        {
            if (active < 0 || active >= count) return -1;
            return (int)Math.Max(0L, Math.Min(count - 1L, active + (long)delta));
        }

        // A nested close button marks a tab, but only its parent may be invoked.
        // Read each UIA name once. Several tabs can have the exact same title.
        private static string TabTitle(AutomationElement button)
        {
            if (button.Current.IsOffscreen) return null;
            foreach (AutomationElement child in button.FindAll(TreeScope.Children, Kind(ControlType.Button)))
            {
                string label = child.Current.Name ?? "";
                foreach (string prefix in CloseTabPrefixes)
                    if (label.StartsWith(prefix, StringComparison.Ordinal)) return label.Substring(prefix.Length);
            }
            return null;
        }

        internal sealed class TabStrip
        {
            internal AutomationElement[] Tabs;
            internal string[] Titles;
            internal int Active;
        }

        internal static TabStrip ReadTabs(IntPtr window, bool lightsOnly = false)
        {
            if (window == IntPtr.Zero || window != Window()) return null;
            var root = AutomationElement.FromHandle(window);
            // Keep the lamps steady while a picker is open. Actions still
            // require an unobstructed tab strip.
            if (!lightsOnly && root.FindFirst(TreeScope.Descendants, Kind(ControlType.Window)) != null) return null;
            var anchors = root.FindAll(TreeScope.Descendants, Named(ControlType.Button, NewTabLabels));
            if (anchors.Count != 1 || (!lightsOnly && ClosedPicker(anchors[0]) == null)) return null;
            var bar = TreeWalker.ControlViewWalker.GetParent(anchors[0]);
            if (bar == null || bar.Current.ControlType != ControlType.Group) return null;
            var tabs = bar.FindAll(TreeScope.Children, Kind(ControlType.Button))
                .Cast<AutomationElement>().Select(t => new { Element = t, Title = TabTitle(t) })
                .Where(t => t.Title != null).ToArray();
            int active = Array.FindIndex(tabs, t => TabSelected(t.Element));
            if (active < 0 || Array.FindIndex(tabs, active + 1, t => TabSelected(t.Element)) >= 0) return null;
            var bounds = tabs.Select(t => t.Element.Current.BoundingRectangle).ToArray();
            double y = bounds[active].Top + bounds[active].Height / 2;
            if (bounds.Any(b => b.IsEmpty || b.Width <= 0 || b.Top >= y || b.Bottom <= y)) return null;
            int[] order = TabOrder(bounds.Select(b => b.Left + b.Width / 2).ToArray());
            if (order.Length == 0) return null;
            return new TabStrip { Tabs = order.Select(i => tabs[i].Element).ToArray(),
                Titles = order.Select(i => tabs[i].Title).ToArray(), Active = Array.IndexOf(order, active) };
        }

        internal static int[] TabLights(int count, int active)
        {
            var lights = new int[OrcaSlots.DigitCount];
            if (active >= 0 && active < count)
                for (int i = 0; i < lights.Length && i < count; i++) lights[i] = active == i ? 2 : 1;
            return lights;
        }

        internal static int[] ReadTabLights()
        {
            var strip = ReadTabs(Window(), true);
            return strip == null ? TabLights(0, -1) : TabLights(strip.Tabs.Length, strip.Active);
        }

        internal static bool AdjacentTab(IntPtr window, bool right, Func<bool> valid, int steps = 1)
        {
            if (!valid() || steps < 1) return false;
            var strip = ReadTabs(window);
            return strip != null && SelectTab(window, strip,
                OffsetTab(strip.Tabs.Length, strip.Active, right ? steps : -steps), valid);
        }

        internal static bool SelectTab(IntPtr window, TabStrip strip, int next, Func<bool> valid)
        {
            if (strip == null || next < 0 || next >= strip.Tabs.Length || !valid()) return false;
            var tabs = strip.Tabs;
            if (next == strip.Active) return true;
            if (!TabSelected(tabs[strip.Active]) || tabs[next].Current.IsOffscreen ||
                !valid() || !Invoke(tabs[next], window)) return false;

            // Let the selection settle before the dispatcher takes another tap.
            for (int i = 0; i < 12 && valid(); i++)
            {
                if (TabSelected(tabs[next])) return true;
                Thread.Sleep(12);
            }
            return false;
        }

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
