using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Cxt1024Bridge
{
    // These checks use delegate fakes and synthetic rollout records only.
    // No UI Automation, key injection, real task, or model action is invoked.
    internal static class AuditL1Tests
    {
        private const string Url = "https://chatgpt.com/";

        internal static void Run()
        {
            ModelIntentTests.Run();
            SidePanelControlTests.Run();
            BrowserFocusChecks();
            WorkspaceLayoutChecks();
            CachedSlotChecks();
            MenuExpansionChecks();
            CompactPositionChecks();
            CurrentWindowsControls();
            UltraChoiceChecks();
            SidebarSelectionChecks();
            // Rollout/colour checks live in CodexTaskStateTests so Windows and
            // the portable status suite execute the same regression coverage.
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("L1 audit regression: " + name);
        }

        private static void MenuExpansionChecks()
        {
            Check(ChatGptAutomation.ResolveReasoningMenuExpanded("选择强度", true, false), "visible menu beats stale native collapsed state");
            Check(ChatGptAutomation.ResolveReasoningMenuExpanded("Select effort", false, false), "open trigger beats stale native collapsed state");
            Check(!ChatGptAutomation.ResolveReasoningMenuExpanded("GPT-6 Astra 高", false, true), "closed label beats stale native expanded state");
            Check(ChatGptAutomation.ResolveReasoningMenuExpanded("GPT-6 Astra 高", true, false), "slider prevents premature closed result");
            Check(ChatGptAutomation.ResolveReasoningMenuExpanded("legacy menu", false, true), "legacy menu retains native expansion state");
            int requests = 0;
            int reads = 0;
            Check(ChatGptAutomation.ChangeMenuExpansion(false, delegate { return false; },
                delegate { requests++; }, delegate(int ms) { }), "closed menu stays closed");
            Check(requests == 0, "do not toggle an already closed menu");
            Check(ChatGptAutomation.ChangeMenuExpansion(false, delegate { return ++reads < 4; },
                delegate { requests++; }, delegate(int ms) { }), "wait for fresh asynchronous state");
            Check(requests == 1 && reads == 4, "only one collapse while waiting");
            requests = 0;
            reads = 0;
            Check(!ChatGptAutomation.ChangeMenuExpansion(false, delegate { reads++; return true; },
                delegate { requests++; }, delegate(int ms) { }), "API success without closed state fails");
            Check(requests == 1 && reads == 21, "broken provider wait is bounded");
            requests = 0;
            reads = 0;
            Check(ChatGptAutomation.ChangeMenuExpansion(true, delegate { return ++reads >= 3; },
                delegate { requests++; }, delegate(int ms) { }), "expansion also waits for current state");
            Check(requests == 1, "only one expand request");
        }

        private static void UltraChoiceChecks()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cxt-k1-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, ChatGptAutomation.Pro22UltraPreference);
            try
            {
                Check(!ChatGptAutomation.Pro22UltraEnabled(dir), "default 22E4 Pro prompts manually");
                File.WriteAllText(path, "yes");
                Check(!ChatGptAutomation.Pro22UltraEnabled(dir), "reject invalid preference");
                File.WriteAllText(path, "use-full-access" + Environment.NewLine);
                Check(ChatGptAutomation.Pro22UltraEnabled(dir), "explicit per-user Ultra setting");
            }
            finally
            {
                File.Delete(path);
                Directory.Delete(dir);
            }

            const string title = "是否启用 Ultra 搭配完整访问权限？", choice = "使用完整访问权限";
            int clicks = 0;
            Func<bool> active = delegate { return true; };
            Func<bool> click = delegate { clicks++; return true; };
            Check(!ChatGptAutomation.DispatchUltraChoice(true, true, false, title, choice, active, click), "manual 22E4 Pro");
            Check(!ChatGptAutomation.DispatchUltraChoice(false, true, true, title, choice, active, click), "no encoder context");
            Check(!ChatGptAutomation.DispatchUltraChoice(true, true, true, title, choice, delegate { return false; }, click), "foreground changed");
            foreach (string unrelated in new[] { "运行命令？", "Use Pro with Full access?", "Grant this command full access to Ultra?", "使用 Ultra 读取文件需要完整访问权限？", "使用 Ultra 授予其他程序完整访问权限？" })
                Check(!ChatGptAutomation.DispatchUltraChoice(true, true, true, unrelated, choice, active, click), "ignore other dialogs");
            foreach (string other in new[] { "继续", "允许", "Continue", "Always allow", "使用完整访问权限并继续" })
                Check(!ChatGptAutomation.DispatchUltraChoice(true, true, true, title, other, active, click), "ignore other choices");
            Check(clicks == 0, "no action on any rejected request");
            Check(ChatGptAutomation.IsUltraFullAccessDialogName("是否要在完整访问权限下使用 Ultra？") &&
                ChatGptAutomation.IsUltraFullAccessDialogName("要使用具有完整访问权限的 Ultra 吗？"), "localized Ultra questions");
            Check(ChatGptAutomation.DispatchUltraChoice(true, true, true, title, choice, active, click) && clicks == 1, "confirm once on an opted-in K1 press");
            Check(ChatGptAutomation.DispatchUltraChoice(true, true, true, "Use Ultra with Full access?", "Use Full access", active, click) && clicks == 2, "current English labels");
            Check(ChatGptAutomation.DispatchUltraChoice(true, false, false, title, choice, active, click) && clicks == 3, "legacy keyboard behavior");
            Check(!ChatGptAutomation.DispatchUltraChoice(true, true, true, title, choice, active, delegate { clicks++; return false; }) && clicks == 4, "no retries");
            Console.WriteLine("PASS: K1 Ultra opt-in, guarded single confirmation and unrelated prompt isolation (simulated).");
        }

        private static void CurrentWindowsControls()
        {
            string[] efforts = { "Light", "Medium", "High", "Extra High", "Max", "Ultra" };
            for (int i = 0; i < efforts.Length; ++i)
            {
                string name = "GPT-6.3 Astra " + efforts[i];
                Check(ChatGptAutomation.ParseCompactAstraPosition(name + "，第 " + (i+1) + " 项，共 7 项。") == i, "seven-position Astra menu " + i);
                Check(ChatGptAutomation.ParseCompactAstraPosition(name + ", " + (i+1) + " of 7.") == i, "English Astra menu " + i);
                Check(ChatGptAutomation.AstraReasoningMatches(name, i), "Astra confirmation " + i);
            }
            Check(ChatGptAutomation.AstraReasoningMatches("GPT-6.3 Astra  Max", 4), "nonbreaking space in current selector");
            Check(ChatGptAutomation.IsSolReasoningSelectorName("GPT-6.2 Sol 高") &&
                ChatGptAutomation.ParseCompactSolPosition("GPT-6.2 Sol 最高，第 5 项，共 6 项。") == 4, "Sol labels");
            Check(!ChatGptAutomation.IsAstraModelLabel("GPT-6.3 Astra Pro") &&
                !ChatGptAutomation.IsAstraReasoningSelectorName("GPT-6.3 Astra Pro High") &&
                !ChatGptAutomation.IsAstraReasoningSelectorName("GPT-6.3 Astra Persistent"), "reject other presets");
            Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra Persistent, 7 of 7.") < 0 &&
                ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra High, 5 of 7.") < 0 &&
                ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra Max, 5 of 8.") < 0, "reject incompatible positions");
            // Captured in the Windows 26.1212 menu. The closed button
            // says 高 while the slider announces 深度 for the very same stop.
            Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra 深度，第 3 项，共 7 项。") == 2 &&
                ChatGptAutomation.AstraReasoningMatches("GPT-6.3 Astra   高", 2), "localized Astra High");
            Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra Deep, 3 of 7.") == 2 &&
                ChatGptAutomation.ParseCompactSolPosition("GPT-6.2 Sol 深度，第 3 项，共 7 项。") == 2, "description versus selector label");
            Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra Persistent, 6 of 7.") < 0 &&
                ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra 深度，第 7 项，共 7 项。") < 0 &&
                ChatGptAutomation.ParseCompactAstraPosition("GPT-6.3 Astra    , 3 of 7.") < 0 &&
                ChatGptAutomation.ParseCompactAstraPosition("GPT-6.2 Sol 深度，第 3 项，共 7 项。") < 0, "reject invalid description, model or position");
            Check(ChatGptAutomation.IsCompactFastToggleName("快速") &&
                !ChatGptAutomation.IsCompactFastToggleName("Persistent"), "only fast checkbox");
            Check(ChatGptAutomation.SidebarStepKey(false) == Vk.OemOpenBrackets &&
                ChatGptAutomation.SidebarStepKey(true) == Vk.OemCloseBrackets, "Windows K2 sidebar directions");
            Check(ChatGptAutomation.IsResponseMenuButton("更多操作","x [@container_style(--actions-opacity:0)]") &&
                !ChatGptAutomation.IsResponseMenuButton("更多操作","sidebar-item") &&
                !ChatGptAutomation.IsResponseMenuButton("反馈","--actions-opacity"), "response actions only");
            Check(ChatGptAutomation.IsBranchMenuItem("在新聊天中创建分支") &&
                !ChatGptAutomation.IsBranchMenuItem("新聊天") && !ChatGptAutomation.IsBranchMenuItem("钩子统计信息"), "only the branch command");
            Console.WriteLine("PASS: Windows Codex 26.1212 selectors, K1/K2, branch menu and seven-position effort control.");
        }

        private static void CompactPositionChecks()
        {
            for (int rank = 0; rank <= 5; rank++)
            {
                Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6 Astra 深度，第 " + (rank + 1) + " 项，共 6 项。") == rank,
                    "Chinese live slider position " + rank);
                Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6 Astra High, " + (rank + 1) + " of 6.") == rank,
                    "English live slider position " + rank);
            }
            Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-5.6 Sol High, 3 of 6.") == -1, "reject other model live status");
            Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6 Astra High, 3 of 7.") == -1, "reject changed slider topology");
            Check(ChatGptAutomation.ParseCompactAstraPosition("GPT-6 Astra High, 0 of 6.") == -1, "reject zero position");
            Check(ChatGptAutomation.ParseCompactAstraPosition("a task called GPT-6 Astra High, 3 of 6.") == -1, "reject title-like prefix");
            Check(ChatGptAutomation.ParseCompactAstraPosition(null) == -1, "missing live status fails closed");
        }

        private static void BrowserFocusChecks()
        {
            string executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"WindowsApps\OpenAI.Codex_26.924.2738.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe");
            var request = ChatGptAutomation.BuildBuiltInBrowserRequest(executable, Url);
            Check(request.FileName == executable && request.Arguments == "\"" + Url + "\"",
                "HTTP URL goes to exact Codex executable as one argument");
            Check(!request.UseShellExecute && request.CreateNoWindow,
                "no OS URL association or console window");
            const string threadId = "12345678-1234-1234-1234-123456789abc";
            var navigation = ChatGptAutomation.BuildThreadNavigationRequest(executable, threadId);
            Check(navigation.FileName == executable && navigation.Arguments == "\"codex://threads/" + threadId + "\"" &&
                !navigation.UseShellExecute && navigation.CreateNoWindow, "thread navigation uses the exact packaged app");
            bool invalidThread = false;
            try { ChatGptAutomation.BuildThreadNavigationRequest(executable, threadId + "\" --bad"); }
            catch (ArgumentException) { invalidThread = true; }
            Check(invalidThread, "thread navigation rejects non-UUID arguments");
            string complex = "https://chatgpt.com/c/example?one=1&two=a%20b#part";
            Check(ChatGptAutomation.BuildBuiltInBrowserRequest(executable, complex).Arguments == "\"" + complex + "\"",
                "query and fragment stay within the URL argument");
            Check(ChatGptAutomation.BuildBuiltInBrowserRequest(executable, "http://example.com/").Arguments ==
                "\"http://example.com/\"", "HTTP compatibility retained");
            foreach (string path in new[] { null, "", @"C:\temp\ChatGPT.exe", executable.Replace("OpenAI.Codex_", "Other_"),
                executable.Replace("__2p2nqsd0c76g0", "__wrongpublisher"), executable.Replace("ChatGPT.exe", "cmd.exe") })
                Check(!ChatGptAutomation.IsPackagedCodexExecutable(path), "untrusted executable rejected");

            foreach (string invalid in new[] { null, "", "chatgpt.com", "file:///C:/test",
                "javascript:alert(1)", "codex://threads/new", "https://user:pass@chatgpt.com/",
                "https://chatgpt.com/\" --anything", "https://chatgpt.com/\r\n", " https://chatgpt.com/" })
            {
                bool rejected = false;
                try { ChatGptAutomation.BuildBuiltInBrowserRequest(executable, invalid); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected, "non-web/credential URL rejected before dispatch");
            }

            int launches = 0;
            string lastArgument = null;
            string trace = null;
            Action<System.Diagnostics.ProcessStartInfo> launch = delegate(System.Diagnostics.ProcessStartInfo value)
                { launches++; lastArgument = value.Arguments; };
            Action<string> report = delegate(string value) { trace = value; };
            Check(ChatGptAutomation.DispatchBuiltInBrowserRequest(executable, Url, delegate { return true; }, launch, report),
                "valid original context dispatches");
            Check(launches == 1 && lastArgument == request.Arguments, "exactly one native launch, no typing callbacks");
            Check(trace.Contains("asynchronous"), "dispatch is not reported as loaded");

            Check(!ChatGptAutomation.DispatchBuiltInBrowserRequest(executable, Url, delegate { return false; }, launch, report),
                "abandoned input context cancels");
            Check(launches == 1 && trace.Contains("cancelled"), "cancelled action has no launch or fallback");
            Check(!ChatGptAutomation.DispatchBuiltInBrowserRequest(executable, Url, null, launch, report),
                "missing bound-window guard fails closed");
            Check(launches == 1, "unguarded entry point must not launch");

            launches = 0;
            Check(!ChatGptAutomation.DispatchBuiltInBrowserRequest(executable, Url, delegate { return true; },
                delegate(System.Diagnostics.ProcessStartInfo value) { launches++; throw new System.ComponentModel.Win32Exception(2); }, report),
                "missing native handler is an explicit failure");
            Check(launches == 1 && trace.Contains("Win32 error=2"), "handler failure never retries or launches external browser");

            launches = 0;
            Check(!ChatGptAutomation.DispatchBuiltInBrowserRequest(executable, Url, delegate { return true; },
                delegate(System.Diagnostics.ProcessStartInfo value) { launches++; throw new InvalidOperationException(); }, report),
                "invalid launch fails closed");
            Check(launches == 1, "invalid launch has no unsafe input fallback");

            int shortcuts = 0;
            Action send = delegate { shortcuts++; };
            Check(!ChatGptAutomation.DispatchStandaloneNewTask(delegate { return false; }, send, report), "new task cancels stale context");
            Check(!ChatGptAutomation.DispatchStandaloneNewTask(null, send, report), "new task requires a bound window");
            Check(shortcuts == 0, "cancelled new task sends nothing");
            Check(ChatGptAutomation.DispatchStandaloneNewTask(delegate { return true; }, send, report), "standalone command dispatches");
            Check(shortcuts == 1 && trace.Contains("newProjectlessTask") && trace.Contains("not yet confirmed"),
                "standalone command is one shot and not claimed as UI confirmation");
            shortcuts = 0;
            Check(!ChatGptAutomation.DispatchWindowShortcut(null, send) &&
                !ChatGptAutomation.DispatchWindowShortcut(delegate { return false; }, send) && shortcuts == 0,
                "panel shortcuts require the original foreground window");
            Check(ChatGptAutomation.DispatchWindowShortcut(delegate { return true; }, send) && shortcuts == 1,
                "panel shortcut dispatch is immediate and one shot");
        }

        private static void WorkspaceLayoutChecks()
        {
            foreach (string name in new[] { "Enter split view", "进入分屏视图", "進入分割檢視", "Exit full view", "退出完整视图", "退出完整檢視" })
                Check(ChatGptAutomation.IsEnterSplitName(name), "localized full-view exit");
            foreach (string name in new[] { "Hide tabs", "隐藏标签页", "隱藏分頁" })
                Check(ChatGptAutomation.IsHideWorkspaceTabsName(name) && !ChatGptAutomation.IsEnterSplitName(name),
                    "already split controls cannot be toggled again");
            Check(!ChatGptAutomation.IsEnterSplitName("Enter split view notes"), "exact layout names only");
            Check(ChatGptAutomation.IsBrowserAddress("chatgpt.com", Url), "display address without scheme");
            Check(ChatGptAutomation.IsBrowserAddress("https://chatgpt.com/?test=1", Url), "homepage query remains target");
            Check(!ChatGptAutomation.IsBrowserAddress("chatgpt.com.evil.example", Url) &&
                !ChatGptAutomation.IsBrowserAddress("https://example.com/", Url) &&
                !ChatGptAutomation.IsBrowserAddress("https://chatgpt.com/c/old", Url), "wait for requested page before changing layout");
            var root = new System.Windows.Rect(-2000, -1000, 1900, 1000);
            Check(ChatGptAutomation.IsWorkspaceHeader(root, new System.Windows.Rect(-150, -960, 30, 30), true),
                "header geometry supports negative monitor coordinates");
            Check(!ChatGptAutomation.IsWorkspaceHeader(root, new System.Windows.Rect(-150, -800, 30, 30), true),
                "page content cannot impersonate header layout button");
            int reads = 0, invokes = 0, waits = 0;
            Func<bool> enter = delegate { invokes++; return true; };
            Action<int> wait = delegate { waits++; };
            Check(ChatGptAutomation.EnsureBrowserSplit(delegate { return true; }, delegate
            {
                reads++;
                return reads < 3 ? BrowserWorkspaceLayout.Unknown :
                    reads < 5 ? BrowserWorkspaceLayout.Full : BrowserWorkspaceLayout.Split;
            }, enter, wait), "asynchronous URL and layout transitions confirmed");
            Check(invokes == 1 && reads == 20, "slow layout transition is never toggled twice");
            invokes = 0;
            Check(ChatGptAutomation.EnsureBrowserSplit(delegate { return true; }, delegate { return BrowserWorkspaceLayout.Split; }, enter, wait) && invokes == 0,
                "already split browser stays split");
            reads = 0;
            Check(ChatGptAutomation.EnsureBrowserSplit(delegate { return true; }, delegate
            {
                reads++;
                return reads >= 9 && reads < 12 ? BrowserWorkspaceLayout.Full : BrowserWorkspaceLayout.Split;
            }, enter, wait) && invokes == 1, "late native URL arrival cannot undo an early split confirmation");
            invokes = 0;
            bool current = true;
            Check(!ChatGptAutomation.EnsureBrowserSplit(delegate { return current; }, delegate
                { current = false; return BrowserWorkspaceLayout.Full; }, enter, wait) && invokes == 0,
                "focus change during UIA lookup cancels before invocation");
            reads = 0;
            Check(!ChatGptAutomation.EnsureBrowserSplit(delegate { return true; }, delegate
                { reads++; return BrowserWorkspaceLayout.Full; }, enter, wait) && invokes == 1 && reads == 20,
                "unconfirmed provider action times out without retrying");
            Check(!ChatGptAutomation.EnsureBrowserSplit(null, delegate { throw new Exception("must not read"); }, enter, wait),
                "missing browser guard does nothing");
        }

        private static void CachedSlotChecks()
        {
            int reads = 0;
            using (var entered = new ManualResetEvent(false))
            using (var release = new ManualResetEvent(false))
            {
                var registry = new ChatGptTaskSlotRegistry(delegate(int count)
                {
                    if (Interlocked.Increment(ref reads) > 1)
                    {
                        entered.Set();
                        if (!release.WaitOne(5000)) throw new TimeoutException("test catalog release missing");
                    }
                    return new List<ChatGptThreadSlot> { new ChatGptThreadSlot { Id = "cached-task", Title = "task" } };
                });
                Check(registry.GetSlot(1) == null && reads == 0, "cold key never starts catalog I/O");
                registry.Snapshot();
                var cached = registry.GetSlot(1);
                cached.Title = "caller changed clone";
                Check(registry.GetSlot(1).Title == "task" && reads == 1, "cached slots are isolated clones");
                Exception workerError = null;
                var worker = new Thread(delegate()
                {
                    try { registry.Snapshot(); }
                    catch (Exception ex) { workerError = ex; }
                });
                worker.IsBackground = true;
                worker.Start();
                try
                {
                    Check(entered.WaitOne(1000), "background refresh entered blocked catalog");
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Check(registry.GetSlot(1).Id == "cached-task", "key keeps stable slot during blocked refresh");
                    Check(clock.ElapsedMilliseconds < 200 && reads == 2, "key does not wait for catalog lock or invoke reader");
                }
                finally { release.Set(); worker.Join(2000); }
                Check(workerError == null, "background refresh completed normally");
            }
        }

        private static void SidebarSelectionChecks()
        {
            Check(ChatGptAutomation.IsDecoratedSidebarTaskButton("未读 修复键盘", "修复键盘", "group sidebar-item bg-primary-ghost-hover"),
                "unread label keeps primary task button");
            Check(ChatGptAutomation.IsDecoratedSidebarTaskButton("修复键盘 需要用户输入", "修复键盘", "sidebar-item"),
                "waiting status keeps primary task button");
            Check(!ChatGptAutomation.IsDecoratedSidebarTaskButton("未读 修复键盘", "修复", "hover:sidebar-item") &&
                !ChatGptAutomation.IsDecoratedSidebarTaskButton("未读 修复键盘", "归档", "sidebar-item") &&
                !ChatGptAutomation.IsDecoratedSidebarTaskButton("未读 修复键盘", "", "sidebar-item"),
                "decoration fallback rejects unrelated or nonprimary buttons");
            // A, B(X), C, D(X), E: names intentionally repeat, but the selection
            // resolver consumes only authoritative selection scores, never names.
            string[] titles = { "A", "X", "C", "X", "E" };
            Check(titles[1] == titles[3], "duplicate-title fixture");
            var scores = new[] { 0, 0, 10, 0, 0 };
            Check(ChatGptAutomation.AdjacentSidebarTaskIndex(scores, true) == 3, "C -> D with duplicate titles");
            scores[2] = 0;
            scores[3] = 10;
            Check(ChatGptAutomation.AdjacentSidebarTaskIndex(scores, true) == 4, "D -> E, not title-matched B -> C");
            scores[3] = 0;
            scores[0] = 10;
            Check(ChatGptAutomation.AdjacentSidebarTaskIndex(scores, true) == 1, "manual switch overrides previous detent");
            Check(ChatGptAutomation.AdjacentSidebarTaskIndex(scores, false) == -1, "no wrap before first task");
            Check(ChatGptAutomation.AdjacentSidebarTaskIndex(new[] { 0, 10 }, true) == -1, "no wrap after last task");
            Check(ChatGptAutomation.AdjacentSidebarTaskIndex(new[] { 10, 10, 0 }, true) == -1, "ambiguous selection fails closed");
            Check(ChatGptAutomation.AdjacentSidebarTaskIndex(new[] { 0, 1, 2 }, true) == -1, "hover-only rows are not selected");
        }


    }
}
