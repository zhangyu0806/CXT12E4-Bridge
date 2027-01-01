using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

namespace Cxt1024Bridge
{
    // Orca exposes chat rows as accessible buttons. Stay inside the conversation
    // sidebar, never search message bodies or click a guessed screen position.
    internal static partial class OrcaDesktop
    {
        internal sealed class Entry
        {
            internal string Name;
            internal AutomationElement Element;
            internal bool Unread { get { return Name.EndsWith("未读") || Name.EndsWith("Unread", StringComparison.OrdinalIgnoreCase); } }
        }

        internal static IntPtr Window()
        {
            var windows = new List<IntPtr>();
            string exe = Path.Combine(OrcaCatalog.AppDirectory, "Orca.exe");
            foreach (Process p in Process.GetProcessesByName("Orca"))
            using (p)
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase))
                        windows.Add(p.MainWindowHandle);
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            return windows.Contains(foreground) ? foreground : windows.Count == 1 ? windows[0] : IntPtr.Zero;
        }

        private static Condition Kind(ControlType type)
        {
            return new PropertyCondition(AutomationElement.ControlTypeProperty, type);
        }
        private static Condition Named(ControlType type, params string[] names)
        {
            Condition[] options = names.Select(s => (Condition)new PropertyCondition(AutomationElement.NameProperty, s)).ToArray();
            return new AndCondition(Kind(type), options.Length == 1 ? options[0] : new OrCondition(options));
        }

        internal static List<Entry> Rows(IntPtr window)
        {
            var result = new List<Entry>();
            if (window == IntPtr.Zero) return result;
            var root = AutomationElement.FromHandle(window);
            // With project filters enabled, the options button appends the
            // active filter count. Scope matching to the chat header's peers.
            var header = root.FindFirst(TreeScope.Descendants, Named(ControlType.Button,
                "折叠 对话", "Collapse Conversations", "Collapse Chats"));
            var anchor = header ?? root.FindFirst(TreeScope.Descendants, Named(ControlType.Button,
                "对话选项", "Conversation options", "Conversations options", "Chat options", "Chats options"));
            if (anchor == null) return result;
            var panel = TreeWalker.ControlViewWalker.GetParent(anchor);
            if (panel == null) return result;
            bool inChats = false;
            foreach (AutomationElement b in panel.FindAll(TreeScope.Children, Kind(ControlType.Button)))
            {
                string label = b.Current.Name;
                if (!inChats) { inChats = ChatOptions(label); continue; }
                if (label != null && label.Contains(", ") && b.Current.IsEnabled)
                    result.Add(new Entry { Name = label, Element = b });
            }
            return result;
        }

        internal static bool Matches(OrcaChat chat, string name)
        {
            if (string.IsNullOrWhiteSpace(chat.Title) || string.IsNullOrEmpty(name) ||
                !name.StartsWith(chat.Title + ", ", StringComparison.Ordinal)) return false;
            string rest = name.Substring(chat.Title.Length + 2);
            int agentEnd = rest.IndexOf(", ", StringComparison.Ordinal);
            if (agentEnd <= 0) return false;
            string agent = rest.Substring(0, agentEnd);
            if (chat.Agent == "codex" && !agent.Equals("Codex", StringComparison.OrdinalIgnoreCase)) return false;
            string context = rest.Substring(agentEnd + 2);
            if (chat.Worktree.StartsWith("folder:", StringComparison.Ordinal))
                return context.StartsWith("没有项目, ") || context.StartsWith("No project, ", StringComparison.OrdinalIgnoreCase)
                    || context.StartsWith(chat.Workspace + ", ", StringComparison.Ordinal);
            return !string.IsNullOrEmpty(chat.Repo) &&
                (context.StartsWith(chat.Repo + " · " + chat.Workspace + ", ", StringComparison.Ordinal) ||
                 context.StartsWith(chat.Repo + ", ", StringComparison.Ordinal));
        }

        internal static Entry Unique(List<Entry> rows, List<OrcaChat> chats, OrcaChat chat)
        {
            var candidates = rows.Where(r => Matches(chat, r.Name)).ToArray();
            if (candidates.Length != 1 || chats.Count(c => Matches(c, candidates[0].Name)) != 1) return null;
            return candidates[0];
        }

        internal static bool ChatOptions(string name)
        {
            return !string.IsNullOrEmpty(name) && new[] { "对话选项", "Conversation options", "Conversations options", "Chat options", "Chats options" }
                .Any(s => name == s || name.StartsWith(s + "（", StringComparison.Ordinal) || name.StartsWith(s + " (", StringComparison.Ordinal));
        }

        internal static bool Active(IntPtr window, OrcaChat chat)
        {
            return ActiveIndex(window, new[] { chat }) == 0;
        }

        // A single UIA scan for all numbered tabs, including on a fast turn.
        // -1 means no numbered selection. -2 means the selection is ambiguous.
        internal static int ActiveIndex(IntPtr window, OrcaChat[] chats)
        {
            if (window == IntPtr.Zero || chats.Length == 0) return -1;
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < chats.Length; ++i)
                foreach (var prefix in new[] { "关闭选项卡 ", "Close tab ", "关闭标签页 " })
                {
                    var key = prefix + chats[i].Title;
                    names[key] = names.ContainsKey(key) ? -2 : i;
                }
            var matches = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Named(ControlType.Button, names.Keys.ToArray()));
            int selected = -1;
            foreach (AutomationElement close in matches)
            {
                if (close.Current.IsOffscreen || !ActiveTab(close)) continue;
                int index;
                if (selected != -1 || !names.TryGetValue(close.Current.Name, out index)) return -2;
                selected = index;
            }
            return selected;
        }

        private static bool ActiveTab(AutomationElement close)
        {
            var tab = TreeWalker.ControlViewWalker.GetParent(close);
            if (tab == null || tab.Current.ControlType != ControlType.Button) return false;
            if (Selected(tab) || tab.Current.HasKeyboardFocus ||
                (tab.Current.ClassName ?? "").Split(' ').Contains("bg-pill-active-bg")) return true;
            var tabs = TreeWalker.ControlViewWalker.GetParent(tab);
            if (tabs == null) return false;
            int count = 0;
            foreach (AutomationElement button in tabs.FindAll(TreeScope.Children, Kind(ControlType.Button)))
            {
                string label = button.Current.Name ?? "";
                if (label.Contains("关闭选项卡 ") || label.Contains("Close tab ") || label.Contains("关闭标签页 ")) count++;
            }
            return count == 1;
        }

        private static bool Invoke(AutomationElement element, IntPtr window)
        {
            object p;
            if (element == null || !element.Current.IsEnabled ||
                !element.TryGetCurrentPattern(InvokePattern.Pattern, out p) ||
                NativeMethods.GetForegroundWindow() != window) return false;
            ((InvokePattern)p).Invoke();
            return true;
        }

        internal static bool Command(IntPtr window, params string[] labels)
        {
            if (window == IntPtr.Zero || Window() != window || NativeMethods.GetForegroundWindow() != window) return false;
            var matches = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Named(ControlType.Button, labels));
            return matches.Count == 1 && Invoke(matches[0], window);
        }

        private static AutomationElement Editor(AutomationElement root)
        {
            var chat = ChatPane(root);
            if (chat == null) return null;
            var edits = chat.FindAll(TreeScope.Descendants, Kind(ControlType.Edit));
            var inputs = edits.Cast<AutomationElement>().Where(e => e.Current.IsEnabled && !e.Current.IsOffscreen &&
                e.Current.IsKeyboardFocusable && (e.Current.ClassName ?? "").Split(' ').Contains("ProseMirror")).ToArray();
            return inputs.Length == 1 ? inputs[0] : null;
        }

        internal static bool FocusEditor(IntPtr window, OrcaChat target = null)
        {
            if (window == IntPtr.Zero || Window() != window || NativeMethods.GetForegroundWindow() != window) return false;
            var input = Editor(AutomationElement.FromHandle(window));
            if (input == null || (target != null && !Active(window, target)) ||
                NativeMethods.GetForegroundWindow() != window) return false;
            if (!input.Current.HasKeyboardFocus) input.SetFocus();
            for (int i = 0; i < 5 && NativeMethods.GetForegroundWindow() == window; i++)
            {
                if (input.Current.HasKeyboardFocus) return true;
                Thread.Sleep(20);
            }
            return false;
        }

        private static bool WorkspaceView(IntPtr window)
        {
            return window != IntPtr.Zero && AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
                Named(ControlType.Button, "工作区选项", "Workspace options", "Workspaces options",
                    "展开 工作区", "折叠 工作区", "Expand Workspaces", "Collapse Workspaces")) != null;
        }

        internal static bool Open(OrcaChat chat, List<OrcaChat> chats, IntPtr origin, OrcaCatalog catalog)
        {
            IntPtr window = Window();
            if (window == IntPtr.Zero || NativeMethods.GetForegroundWindow() != origin) return false;
            if (window != origin && !ForegroundWindowActivator.Activate(window)) return false;
            var rows = Rows(window);
            if (rows.Count == 0 && !WorkspaceView(window) && AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
                Named(ControlType.Button, "对话选项", "Conversation options", "Conversations options", "Chat options", "Chats options",
                "展开 对话", "Expand Conversations", "Expand Chats", "折叠 对话", "Collapse Conversations", "Collapse Chats",
                "搜索 bots、工作区和浏览器标签页", "Search bots, workspaces, and browser tabs")) == null &&
                Command(window, "切换侧边栏", "Toggle sidebar"))
            {
                Thread.Sleep(180);
                rows = Rows(window);
            }
            if (rows.Count == 0 && Command(window, "展开 对话", "Expand Conversations", "Expand Chats"))
            {
                Thread.Sleep(130);
                rows = Rows(window);
            }
            Func<bool> foreground = () => NativeMethods.GetForegroundWindow() == window;
            Entry entry = Unique(rows, chats, chat);
            if (entry != null)
            {
                if (!Matches(chat, entry.Element.Current.Name) ||
                    !Invoke(entry.Element, window)) return false;
            }
            else if (rows.Any(r => Matches(chat, r.Name))) return false;
            else if (rows.Count == 0 && catalog.SoleLocalChat(chat))
            {
                if (!catalog.ActivateSoleChat(chat, foreground, () => Active(window, chat))) return false;
            }
            else if (!JumpToTab(window, chat, catalog)) return false;
            for (int i = 0; i < 8; i++)
            {
                if (i > 0) Thread.Sleep(100);
                if (!foreground()) return false;
                try
                {
                    if (Active(window, chat) && foreground()) return true;
                }
                catch (ElementNotAvailableException) { /* tab strip is being rebuilt */ }
            }
            Logger.Warn("Orca: target tab not confirmed after navigation.");
            return false;
        }

        internal static int Probe()
        {
            var catalog = new OrcaCatalog();
            var list = catalog.Read();
            var bots = catalog.ReadBots();
            Console.WriteLine("Orca: {0} local bots with open Home Chat, {1} distinct home IDs.",
                bots.Count, bots.Select(b => b.HomeId).Distinct().Count());
            var window = Window();
            var rows = Rows(window);
            var path = Path.Combine(Path.GetDirectoryName(Logger.LogPath), "orca-slots.txt");
            var slots = new OrcaSlots(File.Exists(path) && new FileInfo(path).Length < 1024 ? File.ReadAllLines(path) : null);
            slots.Update(list, rows);
            var trees = catalog.ProbeTrees();
            bool jumpAvailable = window != IntPtr.Zero && JumpButton(AutomationElement.FromHandle(window)) != null;
            Console.WriteLine("Orca: {0} local chats, {1} sidebar rows, app={2}, workspacesView={3}",
                list.Count, rows.Count, window != IntPtr.Zero, WorkspaceView(window));
            int matches = 0;
            for (int i = 0; i < slots.Items.Length; i++)
            {
                var c = slots.Items[i];
                if (c == null) continue;
                var target = Unique(rows, list, c);
                object pattern;
                bool canInvoke = target != null && target.Element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern);
                bool route = rows.Count == 0 && catalog.CanRoute(c, trees);
                bool jump = (rows.Count != 0 || !catalog.SoleLocalChat(c)) && jumpAvailable &&
                    !rows.Any(r => Matches(c, r.Name)) && catalog.CanJump(c, false);
                if (canInvoke || jump || (route && window != IntPtr.Zero)) matches++;
                Console.WriteLine("Chat {0}: {1}, unique={2}, invokable={3}, unread={4}, active={5}, workspaceEligible={6}, jumpEligible={7}",
                    i + 1, c.State, target != null, canInvoke, target != null && target.Unread,
                    window != IntPtr.Zero && Active(window, c), route, jump);
            }
            if (window != IntPtr.Zero)
            {
                var root = AutomationElement.FromHandle(window);
                Console.WriteLine("Orca controls: composer={0}, model={1}, new={2}, left={3}, right={4}, split={5}, newTab={6}",
                    Editor(root) != null, Selector(root) != null,
                    root.FindAll(TreeScope.Descendants, Named(ControlType.Button, "新对话", "New conversation", "New chat")).Count,
                    root.FindAll(TreeScope.Descendants, Named(ControlType.Button, "切换侧边栏", "Toggle sidebar")).Count,
                    root.FindAll(TreeScope.Descendants, Named(ControlType.Button, "切换右侧边栏", "Toggle right sidebar")).Count,
                    root.FindAll(TreeScope.Descendants, Named(ControlType.Button, "向右拆分", "Split right", "向下拆分", "Split down")).Count,
                    root.FindAll(TreeScope.Descendants, Named(ControlType.Button, NewTabLabels)).Count);
                var slider = root.FindFirst(TreeScope.Descendants, Named(ControlType.Slider, EffortNames));
                var fast = root.FindFirst(TreeScope.Descendants, Named(ControlType.Button, FastNames));
                object range, toggle;
                if (slider != null && slider.TryGetCurrentPattern(RangeValuePattern.Pattern, out range))
                {
                    var r = ((RangeValuePattern)range).Current;
                    Console.WriteLine("Orca effort slider: min={0} max={1} current={2} step={3} readonly={4}", r.Minimum,r.Maximum,r.Value,r.SmallChange,r.IsReadOnly);
                }
                if (fast != null && fast.TryGetCurrentPattern(TogglePattern.Pattern, out toggle))
                    Console.WriteLine("Orca Fast toggle: " + ((TogglePattern)toggle).Current.ToggleState);
            }
            return matches > 0 && matches == Math.Min(OrcaSlots.Count, list.Count) ? 0 : 3;
        }

        private static bool Selected(AutomationElement button)
        {
            object pattern;
            if (button.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern) &&
                ((SelectionItemPattern)pattern).Current.IsSelected) return true;
            if (button.TryGetCurrentPattern(TogglePattern.Pattern, out pattern) &&
                ((TogglePattern)pattern).Current.ToggleState == ToggleState.On) return true;
            var property = AutomationProperty.LookupById(30102);
            string aria = property == null ? "" : (button.GetCurrentPropertyValue(property) as string ?? "");
            return aria.Contains("current=true") || aria.Contains("current=page") || aria.Contains("selected=true");
        }
    }
}
