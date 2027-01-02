using System;
using System.Collections.Generic;
using System.Linq;

namespace Cxt1024Bridge
{
    internal static class OrcaTests
    {
        private static void Check(bool value, string test)
        {
            if (!value) throw new InvalidOperationException("Orca test: " + test);
        }

        private static OrcaChat Chat(int n, AiTaskState state, int time)
        {
            return new OrcaChat { Id = new Guid(n, 0, 0, new byte[8]).ToString("D"), Title = "测试 " + n, Agent = "codex",
                Worktree = "folder:" + Guid.Empty, Repo = "", Workspace = "project", Updated = time, State = state };
        }

        private static void CheckBotOrder()
        {
            var list = Enumerable.Range(1,10).Select(n => Chat(n, AiTaskState.Thinking, n)).ToList();
            foreach (var bot in list) { bot.HomeId = Guid.NewGuid().ToString(); bot.Title = "同名"; }
            var slots = new OrcaSlots(null,true);
            slots.Update(list,null);
            var initial = slots.Ids();
            var names = list.ToDictionary(b => b.Id,b => b.Title);
            var draft = new OrcaBotOrder(new string[8],slots.Ids(),list.Select(b => b.Id),names,true);
            draft.Select(0, initial[7]);
            draft.Select(2, list[9].Id);
            draft.Select(3, OrcaBotOrder.Empty);
            var preview = draft.Preview();
            Check(preview[0] == initial[7] && preview[7] == initial[0] && preview[2] == list[9].Id && preview[3] == null,
                "auto swap, same names, tenth bot, blank slot");
            Check(slots.Ids().SequenceEqual(initial), "no draft mutation");
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Bridge-order-" + Guid.NewGuid() + ".txt");
            try
            {
                var pins = OrcaBotOrder.Save(file, draft.Pins);
                Check(pins.SequenceEqual(OrcaBotOrder.Load(file)), "local pins restart");
                var invalid = (string[])pins.Clone();
                invalid[6] = pins[0];
                try { OrcaBotOrder.Save(file,invalid); Check(false,"duplicates accepted"); }
                catch (System.IO.InvalidDataException) { }
                Check(pins.SequenceEqual(OrcaBotOrder.Load(file)) && !System.IO.File.ReadAllText(file).Contains("同名"),
                    "invalid edit leaves old ID-only file");
                var done = Chat(1,AiTaskState.Completed,60);
                done.HomeId = list[0].HomeId;
                list[0] = done;
                slots.Update(list,null,pins);
                Check(slots.Ids().SequenceEqual(preview) && slots.Snapshot().Last().State == AiTaskState.Completed,
                    "LED and unread follow pinned ID");
                slots.Acknowledge(done);
                slots.Update(list.AsEnumerable().Reverse().ToList(),null,pins);
                Check(slots.Snapshot().Last().State == AiTaskState.Idle && slots.Ids().SequenceEqual(preview), "poll keeps ack and pins");
                var restarted = new OrcaSlots(slots.Ids(),true);
                restarted.Update(list.Where(b => b.Id != pins[0]).ToList(),null,OrcaBotOrder.Load(file));
                Check(restarted.Items[0] == null && restarted.Items[3] == null, "no automatic replacement for absent pins");
                restarted.Update(list,null,pins);
                Check(restarted.Ids().SequenceEqual(preview), "pinned bot reconnect");
                draft.Automatic();
                restarted.Update(list,null,OrcaBotOrder.Save(file,draft.Pins),draft.Reset);
                Check(restarted.Ids().SequenceEqual(initial) && OrcaBotOrder.Load(file).All(x => x == null), "reset and replace");
            }
            finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }
            Console.WriteLine("PASS: shared Orca Bot order, >8 bots, offline pins, blank, reset, restart and unread status.");
        }

        private static void CheckWorkspaceSwitch()
        {
            var chat = Chat(3, AiTaskState.Thinking, 1);
            chat.Worktree = Guid.NewGuid() + "::C:/example/space 中文";
            string guid = Guid.NewGuid().ToString("D");
            var tree = new OrcaCatalog.Worktree {
                id = chat.Worktree, instanceId = guid, hostId = "local",
                identity = new OrcaCatalog.TreeIdentity { key = "wt2:local:" + guid, executionHostId = "local" }
            };
            var agent = new OrcaCatalog.Row { kind = "chat", title = chat.Title, worktreeId = chat.Worktree,
                orcaSessionId = chat.Id, hostId = "local" };
            var rows = new[] { agent };
            bool change = true, stayListed = true, accepted = true;
            int activations = 0;
            var catalog = new OrcaCatalog(delegate(string cmd) {
                if (cmd == "agent list") return new OrcaCatalog.Payload { agents = rows };
                if (cmd == "worktree list") return new OrcaCatalog.Payload { worktrees = new[] { tree } };
                Check(cmd == "worktree activate --worktree identity:wt2:local:" + guid, "fixed identity selector only");
                activations++;
                if (!stayListed) rows = new OrcaCatalog.Row[0];
                return new OrcaCatalog.Payload { activated = accepted, worktreeId = change ? tree.id : "wrong" };
            });
            Check(catalog.ActivateSoleChat(chat, () => true, () => true) && activations == 0, "active 03, empty sidebar");
            Check(catalog.ActivateSoleChat(chat, () => true, () => false) && activations == 1, "workspace remembered behind bot");
            activations = 0;
            Check(catalog.ActivateSoleChat(chat, () => true, () => false) && activations == 1, "01 to 03");
            int checks = 0;
            Check(!catalog.ActivateSoleChat(chat, () => ++checks < 3, () => false) && activations == 1, "foreground changed");
            rows = new[] {agent, new OrcaCatalog.Row {kind="chat", title="another", worktreeId=chat.Worktree}};
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false), "multiple chats");
            rows[1] = new OrcaCatalog.Row {kind="chat", title=chat.Title, worktreeId="another"};
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false), "duplicate tab title");
            rows = new[] { agent };
            agent.hostId = "remote";
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false), "remote chat");
            agent.hostId = "local";
            tree.isArchived = true;
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false), "archived");
            tree.isArchived = false;
            tree.identity.executionHostId = "other";
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false), "remote execution host");
            tree.identity.executionHostId = "local";
            tree.identity.key += " --other";
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false), "invalid selector");
            tree.identity.key = "wt2:local:" + guid;
            Check(OrcaCatalog.LocalSelector(chat, new[]{tree,tree}) == null, "duplicate identity");
            Check(!catalog.ActivateSoleChat(Chat(4,AiTaskState.Idle,1), () => true, () => false) && activations == 1, "folder not activated");
            change = false;
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false) && activations == 2, "unverified workspace");
            change = true; accepted = false;
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false) && activations == 3, "activation declined");
            accepted = true; stayListed = false;
            Check(!catalog.ActivateSoleChat(chat, () => true, () => false) && activations == 4, "closed during activation");
            Console.WriteLine("PASS: Orca single-chat workspace navigation, stable identity, foreground and ambiguity guards.");
        }

        private static void CheckJumpAndStep()
        {
            var chat = Chat(4, AiTaskState.Idle, 1);
            chat.Worktree = "folder:" + Guid.NewGuid().ToString("D");
            chat.Title = "Example, 中文";
            var row = new OrcaCatalog.Row { kind = "chat", hostId = "local", title = chat.Title,
                orcaSessionId = chat.Id, worktreeId = chat.Worktree, workspace = chat.Workspace };
            var inventory = new[] { row };
            var catalog = new OrcaCatalog(cmd => {
                Check(cmd == "agent list", "picker never activates folders or queries by title via CLI");
                return new OrcaCatalog.Payload { agents = inventory };
            });
            Check(catalog.CanJump(chat, true), "folder is available in Jump");
            Check(OrcaDesktop.JumpLabel(chat, "Example, 中文 5小时前活跃 project") &&
                OrcaDesktop.JumpLabel(chat, "Example, 中文 <1分钟前活跃 project") &&
                OrcaDesktop.JumpLabel(chat, "Example, 中文 Active 1m ago project") &&
                !OrcaDesktop.JumpLabel(chat, "Example, 中文 suffix 5小时前活跃 project") &&
                !OrcaDesktop.JumpLabel(chat, "Example, 中文 5小时前活跃 other project") &&
                !OrcaDesktop.JumpLabel(chat, "Example, 中文 5小时前活跃 other") &&
                !OrcaDesktop.JumpLabel(chat, "other Example, 中文 5小时前活跃 project") &&
                !OrcaDesktop.JumpLabel(chat, "Example, 中文 5小时前活跃 project Ctrl + 2"),
                "match queried tab, not recent result or another workspace");
            Check(OrcaDesktop.ChatOptions("对话选项（2 个筛选条件已启用）") &&
                OrcaDesktop.ChatOptions("Chat options (2 filters)") && !OrcaDesktop.ChatOptions("对话选项, Codex"),
                "sidebar filter suffix");
            inventory = new[] { row, new OrcaCatalog.Row { title = chat.Title, kind = "terminal" } };
            Check(!catalog.CanJump(chat, true), "ambiguous open tabs");
            inventory[1].title += " different";
            Check(!catalog.CanJump(chat, true), "title boundary ambiguity");
            inventory = new[] { row };
            row.hostId = "remote";
            Check(!catalog.CanJump(chat, true), "remote title");
            row.hostId = "local"; row.workspace = "moved";
            Check(!catalog.CanJump(chat, true), "workspace changed before selection");
            row.workspace = chat.Workspace; row.orcaSessionId = Guid.NewGuid().ToString("D");
            Check(!catalog.CanJump(chat, true), "replaced while querying");
            row.orcaSessionId = chat.Id; chat.HomeId = chat.Id;
            Check(!catalog.CanJump(chat, true), "Bot excluded");
            chat.HomeId = null; chat.Title = row.title = "unsafe\nquery";
            Check(!catalog.CanJump(chat, true), "control characters excluded");

            foreach (int count in new[] { 1, 6, 18 })
                foreach (bool forward in new[] { false, true })
                    for (int start = -1; start < count; ++start)
                    {
                        int expected = start;
                        for (int step = 1; step < count * 3 + 3; step++)
                        {
                            expected = expected < 0 ? (forward ? 0 : count - 1) :
                                (expected + (forward ? 1 : -1) + count) % count;
                            Check(OrcaSessions.StepIndex(count, start, forward, step) == expected,
                                "coalesced chat navigation equals individual turns");
                        }
                    }
            Check(OrcaSessions.StepIndex(0, -1, true, 1) == -1 && OrcaSessions.StepIndex(6, -2, true, 2) == -1 &&
                OrcaSessions.StepIndex(6, 0, true, 0) == -1 && OrcaSessions.StepIndex(6, 3, false, int.MaxValue) == 2,
                "empty, ambiguous, cancelled or large turn");
            Console.WriteLine("PASS: Orca filtered folder Jump, identity recheck, exact tab labels and multi-step navigation.");
        }

        private static void CheckTabNavigation()
        {
            // UI Automation may enumerate tabs out of visual order on a monitor left of the primary.
            var centers = new[] { -105.5, -441.0, 62.0, -230.0 };
            int[] order = OrcaDesktop.TabOrder(centers);
            Check(order.SequenceEqual(new[] { 1, 3, 0, 2 }), "sort tabs by horizontal screen position");
            Check(OrcaDesktop.TabOrder(null).Length == 0 && OrcaDesktop.TabOrder(new double[0]).Length == 0 &&
                OrcaDesktop.TabOrder(new[] { 20.0 }).SequenceEqual(new[] { 0 }), "missing or single tab");
            foreach (double invalid in new[] { 60.0, double.NaN, double.PositiveInfinity })
                Check(OrcaDesktop.TabOrder(new[] { 30.0, 60.0, invalid }).Length == 0,
                    "ambiguous or invalid tab position");
            Check(order[OrcaDesktop.OffsetTab(4, 1, -1)] == 1 && order[OrcaDesktop.OffsetTab(4, 1, 1)] == 0 &&
                order[OrcaDesktop.OffsetTab(4, 1, 2)] == 2 && order[OrcaDesktop.OffsetTab(4, 3, -2)] == 3,
                "single and combined turns follow screen order");
            Check(OrcaDesktop.OffsetTab(4, 0, -1) == 0 && OrcaDesktop.OffsetTab(4, 3, 1) == 3 &&
                OrcaDesktop.OffsetTab(1, 0, -1) == 0 && OrcaDesktop.OffsetTab(4, 2, int.MaxValue) == 3 &&
                OrcaDesktop.OffsetTab(4, 2, int.MinValue) == 0, "stop at tab edges without wrapping");
            Check(OrcaDesktop.OffsetTab(0, 0, 1) == -1 && OrcaDesktop.OffsetTab(4, -1, -1) == -1 &&
                OrcaDesktop.OffsetTab(4, 4, 1) == -1, "invalid strip or selection");
            Check(OrcaDesktop.TabLights(4, 1).SequenceEqual(new[] { 1,2,1,1,0,0,0,0,0,0 }) &&
                OrcaDesktop.TabLights(12, 9).SequenceEqual(new[] { 1,1,1,1,1,1,1,1,1,2 }) &&
                OrcaDesktop.TabLights(12, 10).SequenceEqual(Enumerable.Repeat(1, 10)),
                "first ten slots mark present tabs and highlight the selected one only when in range");
            Check(OrcaDesktop.TabLights(0, 0).SequenceEqual(new int[10]) &&
                OrcaDesktop.TabLights(5, -1).SequenceEqual(new int[10]) &&
                OrcaDesktop.TabLights(5, 5).SequenceEqual(new int[10]), "no tab lights without a valid selection");

            var profile = WindowsLayerProfiles.Defaults("pro22", 1);
            Action<int, string, string, string> verify = (hid, control, title, tap) =>
            {
                string output = "";
                Pro22Keys.DefaultTap(hid, 1, (kind, index) => output += kind + index);
                Check(Pro22Keys.ControlId(hid) == control && profile[control] == control && output == tap &&
                    WindowsLayerProfiles.Title(control, "pro22", control, 1) == title, "Orca L1 " + title);
            };
            verify(11, "left.5", "HOM · 左侧标签", "orcaLeft5");
            verify(12, "left.6", "PGU · 右侧标签", "orcaLeft6");
            verify(16, "left.7", "ALT · 对话列表", "orcaLeft7");
            verify(4, "button.4", "＊ · 切换侧边栏", "mapped4");
            verify(5, "button.8", "／ · 切换右侧边栏", "mapped8");
            Check(Pro22Keys.Character(11) == "(" && Pro22Keys.Character(12) == ")" &&
                Pro22Keys.Character(16) == "Back", "NUM HOM, PGU and ALT");
            foreach (int layer in new[] { 0, 3, 4, 5, 6, 7 })
            {
                string output = "";
                Pro22Keys.DefaultTap(11, layer, (kind, index) => output += kind + index);
                Pro22Keys.DefaultTap(12, layer, (kind, index) => output += kind + index);
                Pro22Keys.DefaultTap(16, layer, (kind, index) => output += kind + index);
                Check(output == "left5left6left7", "HOM, PGU and ALT retain navigation on layer " + layer);
            }
            Console.WriteLine("PASS: Orca 22E4 HOM/PGU navigate adjacent tabs, ALT opens the chat list, * and / keep sidebars.");
        }

        private static void CheckWorkspaceLayer()
        {
            Check(ActionEngine.IsWorkspaceDial("pro22", 2, 1) &&
                !ActionEngine.IsWorkspaceDial("pro22", 1, 1) && !ActionEngine.IsWorkspaceDial("pro22", 2, 2) &&
                !ActionEngine.IsWorkspaceDial("pro12", 2, 1) && !ActionEngine.IsWorkspaceDial("keyboard", 2, 1),
                "workspace dial limited to 22E4 L2 K1");
            var rows = OrcaDesktop.WorkspaceRows(new OrcaDesktop.TabStrip { Titles = new[] { "tab", "tab" } });
            Check(rows.Count == 2 && rows[0].TabIndex == 0 && rows[1].TabIndex == 1 &&
                rows[0].Title.StartsWith("01") && rows[1].Title.StartsWith("02"),
                "duplicate tab titles retain their numbered positions");
            int[] keys = { 1, 2, 6, 7, 11, 12, 16 };
            string[] labels = { "PRT · PixPin 截图", "SCR · PixPin 贴图", "END · 对话顶部", "PGD · 对话底部",
                "HOM · 左侧标签", "PGU · 右侧标签", "ALT · 模型菜单" };
            var defaults = WindowsLayerProfiles.Defaults("pro22", 2);
            for (int i = 0; i < keys.Length; ++i)
            {
                string tap = "", control = "left." + (i + 1);
                Pro22Keys.DefaultTap(keys[i], 2, (kind, value) => tap += kind + value);
                Check(tap == (i < 2 ? "left" : "orcaWorkspace") + (i + 1) && defaults[control] == control &&
                    WindowsLayerProfiles.Title(control, "pro22", control, 2) == labels[i], "Orca L2 " + labels[i]);
            }

            const int fn = 1 << Pro22Keys.Fn, star = 1 << 4;
            for (int layer = 0; layer < 8; ++layer)
            {
                string output = "";
                var chord = new Pro22Keys((kind, value) => output += kind + value);
                chord.Update(fn, 0, layer);
                chord.Update(fn | star, 2000, layer); chord.Update(fn | star, 2800, layer);
                chord.Update(star, 2900, layer); chord.Update(0, 3000, layer);
                Check(output == (layer == 1 || layer == 2 ? "orcaLayer0" : ""), "FN+* once on layer " + layer);
                output = "";
                chord.Update(1 << Pro22Keys.Num, 3100, layer); chord.Update(0, 3200, layer);
                chord.Update(fn, 3300, layer); chord.Update(fn | star, 4200, layer); chord.Update(0, 4300, layer);
                Check(output == "num1number4" && Pro22Keys.Character(4) == "*", "NUM multiply " + layer);
            }

            var layers = new LayerManager();
            var app = new ForegroundInfo { Window = new IntPtr(44), ProcessName = "Orca", AutomaticLayer = 1 };
            layers.ObserveForeground(app);
            long generation = layers.ContextGeneration;
            Check(!ActionEngine.ToggleOrcaLayer(layers, 2, app.Window, generation) &&
                !ActionEngine.ToggleOrcaLayer(layers, 1, new IntPtr(45), generation), "reject stale layer or window");
            Check(ActionEngine.ToggleOrcaLayer(layers, 1, app.Window, generation) && layers.IsManual &&
                layers.CurrentLayer == 2, "FN+* enters L2");
            Check(!ActionEngine.ToggleOrcaLayer(layers, 2, app.Window, generation), "reject stale generation");
            Check(ActionEngine.ToggleOrcaLayer(layers, 2, app.Window, layers.ContextGeneration) &&
                !layers.IsManual && layers.CurrentLayer == 1, "FN+* restores automatic L1");
            ActionEngine.ToggleOrcaLayer(layers, 1, app.Window, layers.ContextGeneration);
            layers.ObserveForeground(new ForegroundInfo { Window = new IntPtr(45), AutomaticLayer = 3 });
            Check(!layers.IsManual && layers.CurrentLayer == 3, "leaving Orca clears manual L2");
            layers.ObserveForeground(app);
            Check(layers.CurrentLayer == 1 && !layers.IsManual, "return to Orca on L1");
            Console.WriteLine("PASS: Orca 22E4 FN+* toggles L1/L2 within one window, L2 left actions and NUM multiply.");
        }

        private static string Press22(int layer, int key, int milliseconds, bool fn = false, bool numeric = false)
        {
            string output = "";
            var keys = new Pro22Keys((kind, value) => output += kind + value);
            if (numeric)
            {
                keys.Update(1 << Pro22Keys.Num, 0, layer);
                keys.Update(0, 40, layer);
            }
            int modifier = fn ? 1 << Pro22Keys.Fn : 0;
            if (fn) keys.Update(modifier, 50, layer);
            keys.Update(modifier | 1 << key, 1000, layer);
            keys.Update(modifier | 1 << key, 1000 + milliseconds, layer);
            keys.Update(0, 1000 + milliseconds, layer);
            return output;
        }

        private static void CheckDualMode()
        {
            Check(WindowsLayerProfiles.ValidAction("xbox", "rt.l3", 2, "codex.composer") &&
                !WindowsLayerProfiles.Choices("xbox", "rt.l3", 2).Any(c => c.Id == "codex.composer"),
                "inactive L2 Codex override stays readable in Orca mode");
            SessionSource.ForTest(true, true);
            try
            {
                Check(SessionSource.Dual && SessionSource.Orca && SessionSource.CodexEnabled &&
                    ActionEngine.IsOrcaLayer(1) && !ActionEngine.IsOrcaLayer(2) &&
                    !SessionSource.IsCodex(1) && SessionSource.IsCodex(2), "separate Orca and Codex layers");
                Check(ForegroundResolver.ResolveLayer("Orca", "") == 1 &&
                    ForegroundResolver.ResolveLayer("ChatGPT", "") == 2 &&
                    ForegroundResolver.ResolveLayer("OpenAI.Codex", "") == 2 &&
                    ForegroundResolver.ResolveLayer("Codex", "") == 2 &&
                    ForegroundResolver.ResolveLayer("WindowsTerminal", "") != 2, "dual app foreground");
                Check(!ActionEngine.CodexWindowCurrent(2, IntPtr.Zero) &&
                    !ActionEngine.IsWorkspaceDial("pro22", 2, 1) &&
                    !ActionEngine.BatchOrcaTurn(2, 1, EncoderGesture.Clockwise), "no Orca workspace input on Codex");
                Check(TriggerProcessor.EncoderMinimumInterval(2, 1) == 650 &&
                    TriggerProcessor.EncoderMinimumInterval(2, 2) == 300 &&
                    TriggerProcessor.EncoderMinimumInterval(1, 1) == 35, "native Codex and Orca dial timing");
                Check(WindowsLayerProfiles.LayerName(1).Contains("Orca") &&
                    WindowsLayerProfiles.LayerName(2).Contains("Codex"), "dual layer titles");
                foreach (string device in WindowsLayerProfiles.Devices)
                    foreach (int layer in new[] { 1, 2 })
                        foreach (var pair in WindowsLayerProfiles.Defaults(device, layer))
                            Check(!pair.Value.StartsWith("tmux.") &&
                                WindowsLayerProfiles.ValidAction(device, pair.Key, layer, pair.Value),
                                "dual profile " + device + " L" + layer + " " + pair.Key);
                Check(WindowsLayerProfiles.Defaults("xbox", 1)["rt.left"] == "button.4" &&
                    WindowsLayerProfiles.Defaults("xbox", 2)["rt.left"] == "button.9" &&
                    WindowsLayerProfiles.Defaults("xbox", 2)["rt.l3"] == "codex.composer",
                    "dual controller actions follow each app");
                foreach (string device in new[] { "pro12", "keyboard" })
                    Check(WindowsLayerProfiles.Title("button.1", device, "button.1", 1).Contains("Orca") &&
                        WindowsLayerProfiles.Title("button.1", device, "button.1", 2).EndsWith("任务 1"),
                        "dual device button labels " + device);

                int[] left = { 1, 2, 6, 7, 11, 12, 16 };
                string[] labels = { "PRT · PixPin 截图", "SCR · 直接粘贴", "END · 聚焦输入框", "PGD · 侧边聊天",
                    "HOM · 历史后退", "PGU · 历史前进", "ALT · Codex 任务列表" };
                string[] taps = { "left1", "left2", "composer0", "sideChat0", "codexHistory-1", "codexHistory1", "taskList0" };
                var profile = WindowsLayerProfiles.Defaults("pro22", 2);
                for (int i = 0; i < left.Length; i++)
                {
                    string control = Pro22Keys.ControlId(left[i]);
                    Check(Press22(2, left[i], 649) == taps[i] &&
                        WindowsLayerProfiles.Title(profile[control], "pro22", control, 2) == labels[i],
                        "dual L2 tap " + labels[i]);
                    Check(Press22(2, left[i], 650) == "orca" + (OrcaSlots.FirstBot + i), "dual Bot hold " + i);
                }
                var frame = new System.Windows.Rect(-1200, 80, 1000, 760);
                var back = new System.Windows.Rect(-1150, 86, 32, 32);
                var next = new System.Windows.Rect(-1112, 86, 32, 32);
                Check(ChatGptAutomation.IsHistoryPair(frame, back, next, "前进") &&
                    ChatGptAutomation.IsHistoryPair(frame, back, next, "Forward") &&
                    !ChatGptAutomation.IsHistoryPair(frame, back, next, "下一个任务") &&
                    !ChatGptAutomation.IsHistoryPair(frame, next, back, "前进") &&
                    !ChatGptAutomation.IsHistoryPair(frame, back, System.Windows.Rect.Empty, "Forward"),
                    "Codex back and forward must be paired in the title bar");
                back.Offset(0, 180); next.Offset(0, 180);
                Check(!ChatGptAutomation.IsHistoryPair(frame, back, next, "前进"), "ignore embedded history controls");
                Check(Press22(2, 11, 80, numeric: true) == "num1number11" &&
                    Press22(2, 12, 80, numeric: true) == "num1number12", "NUM retains parentheses");
                Check(Pro22Keys.ClipboardShortcut(2, 2, "ChatGPT").Modifiers == DesktopShortcutModifiers.Control &&
                    Pro22Keys.ClipboardShortcut(2, 2, "PixPin") == null, "dual L2 plain paste");
                int[] digits = { 21, 18, 19, 20, 13, 14, 15, 8, 9, 10 };
                for (int n = 0; n < digits.Length; ++n)
                {
                    int key = digits[n];
                    string control = Pro22Keys.ControlId(key);
                    Check(WindowsLayerProfiles.Title(profile[control], "pro22", control, 2) ==
                        n + " · " + (n == 0 ? "新建聊天" : "任务 " + n), "dual Codex key label " + n);
                    Check(Press22(2, key, 649) == (n == 0 ? "codex12" : "task" + n) &&
                        Press22(2, key, 650) == (n == 0 ? "" : "focus" + n), "dual Codex digit " + n);
                    Check(Press22(1, key, 650) == "orca" + (n == 0 ? 10 : n), "dual Orca digit " + n);
                    Check(Press22(2, key, 650, numeric: true) == "num1number" + key, "dual NUM digit " + n);
                }
                Check(Press22(2, 4, 80) == "codex9" && Press22(2, 5, 80) == "codex10", "dual Codex sidebars");
                var engine = new ActionEngine(null, new LayerManager(), null);
                int requested = 0;
                engine.OrcaLayerRequested += (layer, window, generation, deadline) => requested = layer;
                foreach (int layer in new[] { 1, 2 })
                {
                    Check(Press22(layer, 4, 80, fn: true) == "orcaLayer0" &&
                        Press22(layer, 5, 80, fn: true) == "orca" + (OrcaSlots.FirstBot + 7) &&
                        Press22(layer, 21, 80, fn: true) == (layer == 1 ? "orcaNew0" : ""), "dual FN L" + layer);
                    engine.Pro22Action("orcaLayer", 0, layer, new IntPtr(44), 1);
                    Check(requested == layer, "request app switch from L" + layer);
                }
                Check(Press22(1, 6, 80) == "orcaNew0" && Press22(1, 16, 80) == "orcaLeft7" &&
                    Press22(3, 4, 80, fn: true) == "", "dual Orca and other layers");
                Console.WriteLine("PASS: Orca + Codex foreground, profiles, 22E4 digit taps and holds, Bot keys, FN and NUM.");
            }
            finally { SessionSource.ForTest(true); }
        }

        private static void CheckModelGestures()
        {
            bool astra;
            Check(OrcaDesktop.ModelLabel("GPT-6.3-Astra 极致 Fast, Codex", out astra) && astra &&
                OrcaDesktop.ModelLabel("GPT-6.2-Sol Low, Codex", out astra) && !astra, "paired Codex models");
            Check(!OrcaDesktop.ModelLabel("GPT-6.2-Astra Low, Codex", out astra) &&
                !OrcaDesktop.ModelLabel("Opus 5.6 High, Claude", out astra) &&
                OrcaDesktop.Provider("Opus 5.6 High, Claude") == "Claude" &&
                OrcaDesktop.Provider("Example High, Grok") == "Grok" &&
                OrcaDesktop.Provider("权限 完全访问") == null && OrcaDesktop.Provider("Fast") == null,
                "stay on the selected provider, reject unrelated controls");
            Check(OrcaDesktop.DesiredEffort(true, 1, 1, EncoderGesture.CounterClockwise, out astra, 3) == 3 && !astra &&
                OrcaDesktop.DesiredEffort(false, 2, 1, EncoderGesture.Clockwise, out astra, 4) == 1 && astra,
                "combined turns across Sol and Astra");
            for (int max = 1; max <= 6; ++max)
            for (int value = 0; value <= max; ++value)
            {
                Check(OrcaDesktop.LocalEffort(value, max, 1, EncoderGesture.Clockwise, 3) == Math.Min(value+3,max) &&
                    OrcaDesktop.LocalEffort(value, max, 1, EncoderGesture.CounterClockwise, 2) == Math.Max(value-2,0) &&
                    OrcaDesktop.LocalEffort(value, max, 1, EncoderGesture.Press, 1) == max, "per-model slider limits");
            }
            Check(OrcaDesktop.LocalEffort(0,0,1,EncoderGesture.Press,1) < 0 &&
                OrcaDesktop.LocalEffort(5,4,1,EncoderGesture.Clockwise,1) < 0, "invalid slider");
            Check(OrcaDesktop.HighDirection("默认",0,4) > 0 && OrcaDesktop.HighDirection("Medium",1,4) > 0 &&
                OrcaDesktop.HighDirection("High",2,4) == 0 && OrcaDesktop.HighDirection("高",3,5) == 0 &&
                OrcaDesktop.HighDirection("Extra high",3,3) < 0 && OrcaDesktop.HighDirection("Max",4,4) < 0,
                "High by label, including shortened scales and localized defaults");
            Console.WriteLine("PASS: Orca provider scope, preset labels, bounded model scales and coalesced turns.");
        }

        internal static void Run()
        {
            SessionSource.ForTest(true);
            try
            {
                CheckDualMode();
                CheckBotOrder();
                CheckWorkspaceSwitch();
                CheckModelGestures();
                CheckJumpAndStep();
                CheckTabNavigation();
                CheckWorkspaceLayer();
                Check(ForegroundResolver.ResolveLayer("Orca", "") == 1 && ForegroundResolver.ResolveLayer("WindowsTerminal", "") != 2, "Orca L1");
                Check(ForegroundResolver.ResolveLayer("ChatGPT", "") != 1, "Codex detached");
                foreach (string device in WindowsLayerProfiles.Devices)
                foreach (int layer in new[] { 1, 2 })
                foreach (var pair in WindowsLayerProfiles.Defaults(device, layer))
                    Check(!pair.Value.StartsWith("tmux.") && !pair.Value.StartsWith("codex.") &&
                        WindowsLayerProfiles.ValidAction(device, pair.Key, layer, pair.Value), "mapping " + pair.Key);
                bool astra;
                Check(OrcaDesktop.DesiredEffort(false, 1, 1, EncoderGesture.Press, out astra) == 5 && astra, "Ultra");
                Check(OrcaDesktop.DesiredEffort(true, 5, 2, EncoderGesture.Press, out astra) == 2 && astra, "High");
                Check(OrcaDesktop.DesiredEffort(false, 4, 1, EncoderGesture.Clockwise, out astra) == 0 && astra, "Sol to Astra");
                Check(OrcaDesktop.DesiredEffort(true, 0, 1, EncoderGesture.CounterClockwise, out astra) == 4 && !astra, "Astra to Sol");
                Check(OrcaDesktop.DesiredEffort(true, 6, 1, EncoderGesture.Clockwise, out astra) == -1, "skip persistent");
                var taps = new OrcaTapSequence();
                Check(!taps.Tap("a", 1, 0) && taps.Tap("a", 1.349, 0) && !taps.Tap("a", 1.4, 0), "double tap focus and reset");
                Check(!taps.Tap("a", 1.751, 0) && !taps.Tap("b", 1.8, 0) && !taps.Tap("b", 1.9, 1), "different time, chat or context");
                Check(OrcaCatalog.StateOf("working") == AiTaskState.Thinking && OrcaCatalog.StateOf("waiting") == AiTaskState.WaitingForInput &&
                    OrcaCatalog.StateOf("blocked") == AiTaskState.WaitingForInput && OrcaCatalog.StateOf("error") == AiTaskState.Error, "states");
                var folder = "folder:" + Guid.NewGuid();
                var id = Guid.NewGuid().ToString("D");
                var row = new OrcaCatalog.Row { kind="chat", agent="codex", hostId="local", orcaSessionId=id, worktreeId=folder, title="中文, 示例", state="working" };
                var info = new OrcaCatalog.Payload { worktree = new OrcaCatalog.Worktree { id = folder }, botOwned = true };
                Func<string, OrcaCatalog.Payload> query = cmd => cmd == "agent list" ?
                    new OrcaCatalog.Payload { agents = new[] { row, row, new OrcaCatalog.Row {kind="terminal"}, new OrcaCatalog.Row {kind="chat", hostId="remote"} } } : info;
                Check(new OrcaCatalog(query).Read().Count == 0, "bot excluded");
                string botId = Guid.NewGuid().ToString("D");
                string opened = null;
                var home = new OrcaCatalog.Home { id = id, home = true };
                var catalog = new OrcaCatalog(delegate(string cmd) {
                    if (cmd == "agent list") return new OrcaCatalog.Payload { agents = new[]{row} };
                    if (cmd == "bot list") return new OrcaCatalog.Payload { bots = new[] {
                        new OrcaCatalog.Bot { id = botId, name = "测试" },
                        new OrcaCatalog.Bot { id = "invalid --focus", name = "invalid" } } };
                    if (cmd == "bot chats --bot " + botId) return new OrcaCatalog.Payload { chats = new[]{ home } };
                    if (cmd.StartsWith("bot chats open ")) { opened = cmd; return new OrcaCatalog.Payload(); }
                    return info;
                });
                Check(catalog.Read().Count == 0, "no home chat in ordinary list");
                var bot = catalog.ReadBots().Single();
                Check(bot.Id == botId && bot.HomeId == id && bot.State == AiTaskState.Thinking, "bot home joined by validated IDs");
                Check(!catalog.OpenBot(bot, () => false) && opened == null, "cancel stale foreground");
                Check(catalog.OpenBot(bot, () => true) && opened == "bot chats open " + id + " --bot " + botId + " --focus", "focus existing Home Chat");
                opened = null;
                home.closed = true;
                Check(!catalog.OpenBot(bot, () => true) && opened == null, "closed home stays closed");
                home.closed = false; home.id = Guid.NewGuid().ToString("D");
                Check(!catalog.OpenBot(bot, () => true) && opened == null, "changed home not opened");
                info.botOwned = false;
                var valid = new OrcaCatalog(query).Read();
                Check(valid.Count == 1 && valid[0].Id == id && valid[0].State == AiTaskState.Thinking, "local chats deduplicated");
                Check(OrcaDesktop.Matches(valid[0], "中文, 示例, Codex, 没有项目, 工作中"), "comma in title");
                row.worktreeId = "folder:wrong --flag";
                Check(new OrcaCatalog(query).Read().Count == 0, "invalid folder rejected");
                var rows = new List<OrcaDesktop.Entry> { new OrcaDesktop.Entry { Name = "测试 2, Codex, 没有项目, 完成 · 未读" } };
                var list = new List<OrcaChat> { Chat(1, AiTaskState.Thinking, 100), Chat(2, AiTaskState.Completed, 90), Chat(3, AiTaskState.Completed, 80) };
                var slots = new OrcaSlots(null);
                slots.Update(list, rows);
                var view = slots.Snapshot();
                Check(view.Count == 3 && view[0].State == AiTaskState.Thinking && view[1].State == AiTaskState.Completed && view[2].State == AiTaskState.Idle, "initial unread");
                Check(OrcaDesktop.Unique(rows, list, list[1]) != null &&
                    OrcaDesktop.Unique(rows, new List<OrcaChat> {list[1], Chat(2, AiTaskState.Idle, 80)}, list[1]) == null, "ambiguity");
                slots.Acknowledge(list[1]);
                Check(slots.Snapshot()[1].State == AiTaskState.Idle, "ack");
                list[1] = Chat(2, AiTaskState.Completed, 91);
                list[2] = Chat(3, AiTaskState.Completed, 81);
                slots.Update(list, rows);
                Check(slots.Snapshot()[1].State == AiTaskState.Idle && slots.Snapshot()[2].State == AiTaskState.Idle, "reopening a read chat is not a completion");
                list[2] = Chat(3, AiTaskState.Thinking, 102);
                slots.Update(list, rows);
                list.Reverse();
                list[0] = Chat(3, AiTaskState.Completed, 111);
                slots.Update(list, rows);
                slots.Acknowledge(Chat(3, AiTaskState.Completed, 80));
                Check(slots.Items[0].Id == list[2].Id && slots.Snapshot()[2].State == AiTaskState.Completed, "stable identity and stale ack");
                var restored = new OrcaSlots(slots.Ids());
                restored.Update(list, rows);
                Check(restored.Ids().SequenceEqual(slots.Ids()), "restart");
                rows[0].Name = "测试 2, Codex, 没有项目, 完成";
                restored.Update(list, rows);
                Check(restored.Snapshot()[1].State == AiTaskState.Idle, "read in Orca sidebar");
                var more = Enumerable.Range(4, 18).Select(k => Chat(k, AiTaskState.Idle, 200)).ToList();
                more[0].State = AiTaskState.Thinking;
                more[2].State = AiTaskState.WaitingForInput;
                more[7].State = AiTaskState.Error;
                more[8].State = AiTaskState.Thinking;
                more[9].State = AiTaskState.WaitingForInput;
                more[10].State = AiTaskState.Thinking;
                more[16].State = AiTaskState.Error;
                more[17].State = AiTaskState.Thinking;
                restored.Update(more, rows);
                Check(restored.Snapshot().Count == 18 && restored.Items[17].Id == more[17].Id, "18 slots");
                foreach (int length in new[] { 8, 9, 17, 18 })
                {
                    var previous = new OrcaSlots(restored.Ids().Take(length).ToArray());
                    previous.Update(more.AsEnumerable().Reverse().ToList(), rows);
                    Check(previous.Ids().Take(length).SequenceEqual(restored.Ids().Take(length)) &&
                        previous.Ids().Distinct().Count() == 18, "slot migration " + length);
                }
                var tasks = new AiTaskState[10]; var present = new bool[10];
                var leftStates = new AiTaskState[8]; var online = new bool[8];
                var botSlots = new OrcaSlots(null, true);
                var botList = more.Skip(10).ToList();
                foreach (var b in botList) b.HomeId = Guid.NewGuid().ToString("D");
                botSlots.Update(botList, new List<OrcaDesktop.Entry>());
                var botsBefore = botSlots.Ids();
                botSlots = new OrcaSlots(botsBefore, true);
                botSlots.Update(botList.AsEnumerable().Reverse().ToList(), new List<OrcaDesktop.Entry>());
                Check(botSlots.Ids().SequenceEqual(botsBefore) && botSlots.Snapshot().Count == 8, "bot slots persist across restart and reorder");
                LightingController.MapOrca(restored.Snapshot().Concat(botSlots.Snapshot()).ToList(), tasks, present, leftStates, online);
                Check(present.All(p => p) && online.All(p => p) && tasks.SequenceEqual(more.Take(10).Select(c => c.State)) &&
                    leftStates.SequenceEqual(botList.Select(c => c.State)), "digits 01-10, left bots 01-08");
                int zero = Array.IndexOf(Pro22Keys.Digit, 0);
                int fn = 1 << Pro22Keys.Fn, num = 1 << Pro22Keys.Num;
                foreach (bool numeric in new[] { false, true })
                {
                    var colors = ProLighting.Colors22(tasks, present, leftStates, online, numeric);
                    int pos = 3 * ProLighting.Led22(zero);
                    Check(colors[pos] == 30 && colors[pos + 2] == 255 &&
                        colors[3 * ProLighting.Led22(1)] == 170, "independent 0 and PRT colors");
                    Check(colors[3 * ProLighting.Led22(16) + 1] == 255 &&
                        colors[3 * ProLighting.Led22(Pro22Keys.Fn)] == 170, "ALT Bot 7 and FN Bot 8 colors");
                }
                LightingController.MapOrca(restored.Snapshot(), tasks, present, leftStates, online);
                Check(present[9] && !online.Any(p => p), "even eighteen chats leave all bot slots unassigned");
                LightingController.MapOrca(view, tasks, present, leftStates, online);
                var partial = ProLighting.Colors22(tasks, present, leftStates, online, false);
                Check(present.Count(p => p) == 3 && !online.Any(p => p) && !present[9], "no phantom slots");
                Check(partial[3 * ProLighting.Led22(18)] == 170 && partial[3 * ProLighting.Led22(19)] == 85,
                    "working and unread colors on white background");
                var white = new byte[] { 0, 0, 255 };
                var small = ProLighting.Colors(tasks, present, leftStates, online);
                int firstBot = OrcaSlots.FirstBot;
                int[] physical = {firstBot,firstBot+1,1,2, firstBot+2,firstBot+3,3,4, firstBot+4,firstBot+5,5,6};
                for (int k = 1; k <= 12; k++)
                {
                    byte[] expected = k == 3 ? new byte[] {170,255,255} :
                        k == 4 ? new byte[] {85,255,255} : white;
                    Check(small.Skip(3*((k-1)^3)).Take(3).SequenceEqual(expected), "12E4 Pro Orca color " + k);
                    int target = physical[k-1];
                    Check(ActionEngine.OrcaKeySlot("pro12", k, false) == target &&
                        ActionEngine.OrcaKeySlot("pro12", k, true) == target, "12E4 Pro tap and hold " + k);
                    foreach (int layer in new[]{1,2})
                    {
                        string control = "button." + k;
                        string action = WindowsLayerProfiles.Defaults("pro12",layer)[control];
                        Check(action == control && WindowsLayerProfiles.Title(action,"pro12",control,layer)
                            == "键 " + k + " · Orca " + (target >= firstBot ? "Bot " + (target-firstBot+1) : "对话 " + target), "12E4 Pro label " + k);
                    }
                }
                int[] offsets = { 3,2,1,0, 7,6,5,4, 11,10,9,8 };
                for (int active = 1; active < firstBot + OrcaSlots.BotCount; active++)
                {
                    LightingController.MapOrca(new[] { new TerminalSessionStatusSlot {
                        Slot = active, Present = true, State = AiTaskState.Thinking } }, tasks, present, leftStates, online);
                    var frame = ProLighting.Colors(tasks, present, leftStates, online);
                    for (int key = 1; key <= 12; key++)
                        Check(frame.Skip(3 * offsets[key-1]).Take(3).SequenceEqual(physical[key-1] == active ?
                            new byte[] {170,255,255} : white), "12E4 Pro single LED " + active + "/" + key);
                    var frame22 = ProLighting.Colors22(tasks, present, leftStates, online, false);
                    for (int key = 1; key <= 22; key++)
                    {
                        int target22 = key == 22 ? -1 : Pro22Keys.Session[key] > 0 ?
                            firstBot + Pro22Keys.Session[key] - 1 : Pro22Keys.DigitSlot(key);
                        Check(frame22.Skip(3 * ProLighting.Led22(key)).Take(3).SequenceEqual(target22 == active ?
                            new byte[] {170,255,255} : white), "22E4 Pro single LED " + active + "/" + key);
                    }
                }
                Check(ActionEngine.OrcaKeySlot("keyboard",9,true) == 1 &&
                    ActionEngine.OrcaKeySlot("keyboard",4,false) == 0 &&
                    ActionEngine.OrcaKeySlot("xbox",8,false) == 0 &&
                    ActionEngine.OrcaKeySlot("pro22",12,false) == 10, "other devices retain their bindings");
                Console.WriteLine("PASS: Orca bot Home Chat isolation, 12E4 Pro 6+6 and 22E4 Pro 8+10 LEDs, tap, hold, labels and white gaps.");
                for (int k = 1; k <= 22; k++)
                    if (k != 18 && k != 19)
                        Check(partial.Skip(3 * ProLighting.Led22(k)).Take(3).SequenceEqual(white), "white idle/empty key " + k);
                LightingController.MapOrca(null, tasks, present, leftStates, online);
                foreach (bool numeric in new[] { false, true })
                {
                    var empty = ProLighting.Colors22(tasks, present, leftStates, online, numeric);
                    for (int k = 1; k <= 22; k++)
                    {
                        var expected = numeric && k == Pro22Keys.Num ? new byte[] { 200, 255, 255 } : white;
                        Check(empty.Skip(3 * ProLighting.Led22(k)).Take(3).SequenceEqual(expected), "no chats, key " + k);
                    }
                }
                ProLightingTests.VerifyIdle22(partial);
                Console.WriteLine("PASS: Orca 22E4 white backlight, status colors, NUM, simulated 40-minute lights-off and wake.");
                for (int n = 1; n <= 10; n++)
                {
                    int digitKey = Array.IndexOf(Pro22Keys.Digit, n % 10);
                    int key = 1 << digitKey;
                    Check(ActionEngine.OrcaSlotsForButton[Pro22Keys.Legacy[digitKey]] == n, "numeric tap " + n);
                    string output = "";
                    var keys = new Pro22Keys((kind, index) => output += kind + index);
                    for (int layer = 0; layer < 8; layer++)
                    {
                        output = "";
                        keys.Update(key, 0, layer); keys.Update(0, 649, layer);
                        Check(output == "mapped" + Pro22Keys.Legacy[digitKey], "short press keeps layer " + layer);
                        output = "";
                        keys.Update(key, 1000, layer); keys.Update(key, 1650, layer); keys.Update(0, 1700, layer);
                        Check(output == "orca" + n, "global hold once " + n + " layer " + layer);
                        output = "";
                        keys.Update(fn, 2000, layer); keys.Update(fn, 2650, layer);
                        keys.Update(fn | key, 5300, layer); keys.Update(0, 6200, layer);
                        Check(output == (n < 10 ? "taskbar" + n : layer == 1 || layer == 2 ? "orcaNew0" : ""), "FN chord " + n);
                    }
                    output = "";
                    keys.Update(num, 3000, 1); keys.Update(0, 3080, 1);
                    keys.Update(key, 3100, 1); keys.Update(0, 3950, 1);
                    Check(output == "num1number" + digitKey && Pro22Keys.Character(digitKey) == (n % 10).ToString(), "NUM digit " + n);
                }
                for (int n = 1; n <= 8; n++)
                {
                    int left = 1 << Array.IndexOf(Pro22Keys.Session, n);
                    string output = "";
                    var keys = new Pro22Keys((kind, index) => output += kind + index);
                    keys.Update(left, 0, 1); keys.Update(0, 80, 1);
                    string expected = n < 3 ? "left" + n : n == 3 ? "orcaNew0" : n < 8 ? "orcaLeft" + n : "";
                    Check(output == expected, "Orca L1 left tap " + n);
                    output = "";
                    keys.Update(left, 100, 0); keys.Update(0, 750, 0);
                    Check(output == (n == 8 ? "" : "orca" + (firstBot+n-1)), "left work hold " + n);
                    output = "";
                    keys.Update(num, 800, 1); keys.Update(0, 875, 1);
                    keys.Update(left, 900, 7); keys.Update(0, 1550, 7);
                    Check(output == (n == 8 ? "num1" : "num1orca" + (firstBot+n-1)), "left NUM hold " + n);
                }
                const int end = 1 << 6;
                string endControl = Pro22Keys.ControlId(6);
                Check(endControl == "left.3" && Pro22Keys.Character(6) == "=", "END control and NUM label");
                for (int layer = 0; layer < 8; layer++)
                {
                    string action = WindowsLayerProfiles.Defaults("pro22", layer)[endControl];
                    Check(action == endControl && WindowsLayerProfiles.Title(action, "pro22", endControl, layer) ==
                        (layer == 1 ? "END · 新建对话" : layer == 2 ? "END · 对话顶部" : "END · End"), "END profile " + layer);
                    string output = "";
                    var keys = new Pro22Keys((kind, index) => output += kind + index);
                    keys.Update(end, 0, layer); keys.Update(0, 649, layer);
                    Check(output == (layer == 1 ? "orcaNew0" : layer == 2 ? "orcaWorkspace3" : "left3"), "END tap " + layer);
                    output = "";
                    keys.Update(end, 700, layer); keys.Update(end, 1350, layer); keys.Update(0, 1400, layer);
                    Check(output == "orca" + (firstBot + 2), "END hold opens only Bot 03 " + layer);
                    output = "";
                    keys.Update(num, 1500, layer); keys.Update(0, 1550, layer);
                    keys.Update(end, 1600, layer); keys.Update(0, 1700, layer);
                    Check(output == "num1number6", "NUM END types equals " + layer);
                }
                Console.WriteLine("PASS: 22E4 Orca END starts a new chat only on L1, preserving Bot 03, NUM and navigation.");
                for (int layer = 0; layer < 8; layer++)
                {
                    string output = "";
                    var keys = new Pro22Keys((kind, index) => output += kind + index);
                    keys.Update(fn, 0, layer); keys.Update(fn, 6000, layer); keys.Update(0, 6100, layer);
                    Check(output == "", "FN alone never fires " + layer);
                    keys.Update(fn, 6200, layer); keys.Update(fn | (1 << 1), 8200, layer);
                    keys.Update(fn, 8300, layer); keys.Update(fn | (1 << 2), 9400, layer);
                    keys.Update(fn, 9500, layer); keys.Update(fn | (1 << Pro22Keys.Divide), 11000, layer);
                    keys.Update(fn, 11700, layer); keys.Update(0, 13000, layer);
                    Check(output == "taskbar10taskbar11orca" + (firstBot+7), "held modifier and FN+/ " + layer);
                    output = "";
                    keys.Update(fn, 14000, layer); keys.Cancel();
                    keys.Update(fn | (1 << Pro22Keys.Divide), 15000, layer); keys.Update(0, 15100, layer);
                    Check(output == "", "cancelled FN cannot launch");
                    keys.Update(num, 16000, layer); keys.Update(0, 16100, layer);
                    keys.Update(fn, 16200, layer); keys.Update(0, 16300, layer);
                    keys.Update(fn, 16400, layer); keys.Update(fn, 17500, layer); keys.Update(0, 17600, layer);
                    Check(output == "num1number17" && Pro22Keys.Character(Pro22Keys.Fn) == ".", "NUM decimal tap only");
                }
                Console.WriteLine("PASS: Orca stable chat migration, 01-10 digits, Bot 01-08 left lights, FN modifier, delayed chords and NUM.");
            }
            finally { SessionSource.ForTest(false); }
        }
    }
}
