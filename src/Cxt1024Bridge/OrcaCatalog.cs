using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Cxt1024Bridge
{
    // Opt in per Windows user. Leave the existing tmux workflow intact on other PCs.
    internal static class SessionSource
    {
        internal static bool Orca { get; private set; }
        internal static bool Dual { get; private set; }
        internal static bool CodexEnabled { get { return !Orca || Dual; } }
        internal static bool IsCodex(int layer) { return Dual ? layer == 2 : !Orca && layer == 1; }
        internal static string Name { get { return Dual ? "orca+codex" : Orca ? "Orca" : "tmux"; } }
        internal static void Select(string value)
        {
            string source = (value ?? "").Trim();
            Dual = source.Equals("orca+codex", StringComparison.OrdinalIgnoreCase);
            Orca = Dual || source.Equals("orca", StringComparison.OrdinalIgnoreCase);
        }
        internal static void Load()
        {
            string path = Path.Combine(Path.GetDirectoryName(Logger.LogPath), "session-source.txt");
            Select(File.Exists(path) ? File.ReadAllText(path) : "");
        }
        internal static void ForTest(bool orca, bool dual = false) { Select(dual ? "orca+codex" : orca ? "orca" : "tmux"); }
    }

    internal sealed class OrcaChat
    {
        internal string Id, Title, Repo, Workspace, Worktree, Agent, HomeId;
        internal string Identity { get { return HomeId == null ? Id : "bot:" + Id + ":" + HomeId; } }
        internal long Updated;
        internal AiTaskState State;
    }

    internal sealed class OrcaCatalog
    {
        // Deserialize metadata only. Never store the last message, workspace paths or chat titles on disk.
        internal sealed class Reply { public bool ok { get; set; } public Payload result { get; set; } }
        internal sealed class Payload
        {
            public Row[] agents { get; set; }
            public Bot[] bots { get; set; }
            public Home[] chats { get; set; }
            public bool botOwned { get; set; }
            public Worktree worktree { get; set; }
            public Worktree[] worktrees { get; set; }
            public string worktreeId { get; set; }
            public bool activated { get; set; }
        }
        internal sealed class Worktree
        {
            public string id { get; set; }
            public bool isArchived { get; set; }
            public string hostId { get; set; }
            public string instanceId { get; set; }
            public TreeIdentity identity { get; set; }
        }
        internal sealed class TreeIdentity
        {
            public string key { get; set; }
            public string executionHostId { get; set; }
        }
        internal sealed class Bot
        {
            public string id { get; set; }
            public string name { get; set; }
        }
        internal sealed class Home
        {
            public string id { get; set; }
            public bool home { get; set; }
            public bool closed { get; set; }
        }
        internal sealed class Row
        {
            public string orcaSessionId { get; set; }
            public string kind { get; set; }
            public string hostId { get; set; }
            public string worktreeId { get; set; }
            public string workspace { get; set; }
            public string repo { get; set; }
            public string title { get; set; }
            public string agent { get; set; }
            public string state { get; set; }
            public long updatedAt { get; set; }
        }

        internal static string AppDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Orca"); }
        }
        private readonly Dictionary<string, bool> _folders = new Dictionary<string, bool>();
        private readonly Dictionary<string, string> _homes = new Dictionary<string, string>();
        internal Dictionary<string, string> BotNames { get; private set; }
        private Row[] _agents = new Row[0];
        private int _refreshHomes;
        private readonly Func<string, Payload> _query;
        internal OrcaCatalog() : this(Query) { }
        internal OrcaCatalog(Func<string, Payload> query) { _query = query; }

        internal static Payload Parse(string output)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            var response = json.Deserialize<Reply>(output);
            if (response == null || !response.ok || response.result == null)
                throw new InvalidDataException("Orca returned no inventory.");
            return response.result;
        }

        // Only invoke the installed CLI with fixed arguments and validated GUIDs.
        private static Payload Query(string command)
        {
            var start = new ProcessStartInfo(Path.Combine(AppDirectory, "resources", "bin", "orca.exe"),
                command + " --environment local --json")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppDirectory,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                // The desktop process detaches its console. Reading Console.OutputEncoding
                // as a default for stderr fails with an invalid handle after FreeConsole.
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
            };
            CodexAppServerThreadCatalog.PrepareStdioEncoding();
            using (var process = Process.Start(start))
            {
                process.StandardInput.Close();
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(3500))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    throw new TimeoutException("Orca query timed out.");
                }
                if (process.ExitCode != 0 || !output.Wait(500) || !error.Wait(500))
                    throw new IOException("Orca CLI unavailable, exit " + process.ExitCode);
                return Parse(output.Result);
            }
        }

        internal static AiTaskState StateOf(string value)
        {
            switch (value)
            {
                case "working": case "running": return AiTaskState.Thinking;
                case "blocked": case "waiting": return AiTaskState.WaitingForInput;
                case "done": case "completed": return AiTaskState.Completed;
                case "failed": case "error": return AiTaskState.Error;
                default: return AiTaskState.Idle;
            }
        }

        private bool Eligible(string tree)
        {
            if (string.IsNullOrEmpty(tree)) return false;
            if (!tree.StartsWith("folder:", StringComparison.Ordinal)) return true;
            Guid id;
            if (!Guid.TryParseExact(tree.Substring(7), "D", out id)) return false;
            bool keep;
            if (_folders.TryGetValue(tree, out keep)) return keep;
            Payload details = _query("worktree show --worktree folder:" + id.ToString("D"));
            if (details.worktree == null || details.worktree.id != tree || details.worktree.isArchived) return false;
            return _folders[tree] = !details.botOwned;
        }

        private static bool Listed(Row r, OrcaChat chat)
        {
            return r != null && r.kind == "chat" &&
                r.orcaSessionId == chat.Id && r.worktreeId == chat.Worktree && r.title != null &&
                r.title.Trim() == chat.Title && (r.hostId == null || r.hostId == "local");
        }

        internal bool StillListed(OrcaChat chat)
        {
            Row[] rows = _query("agent list").agents;
            return rows != null && rows.Any(r => Listed(r, chat));
        }

        // The jump palette lists open tabs, even when project filters hide
        // chat rows. Require a distinct title among *all* open sessions,
        // including terminals and remote tabs, and a validated local ID.
        internal static bool JumpTarget(OrcaChat chat, Row[] rows)
        {
            if (rows == null || chat == null || chat.HomeId != null || GuidText(chat.Id) == null ||
                string.IsNullOrWhiteSpace(chat.Title) || chat.Title.Any(char.IsControl) ||
                string.IsNullOrWhiteSpace(chat.Worktree) || string.IsNullOrWhiteSpace(chat.Workspace))
                return false;
            if (chat.Worktree.StartsWith("folder:", StringComparison.Ordinal) &&
                GuidText(chat.Worktree.Substring(7)) == null) return false;
            var matches = rows.Where(r => r != null && (r.orcaSessionId == chat.Id ||
                (r.title ?? "").Trim() == chat.Title ||
                (r.title ?? "").Trim().StartsWith(chat.Title + " ", StringComparison.Ordinal))).ToArray();
            return matches.Length == 1 && Listed(matches[0], chat) &&
                matches[0].workspace == chat.Workspace && (matches[0].repo ?? "") == (chat.Repo ?? "");
        }

        internal bool CanJump(OrcaChat chat, bool fresh)
        {
            return JumpTarget(chat, fresh ? _query("agent list").agents : _agents);
        }

        // The Workspaces sidebar has no chat buttons. Activation selects a workspace,
        // not a chat. Only use this route for a single local session with an
        // unambiguous tab title. Never splice a path or title into a CLI command.
        internal static bool SoleChat(OrcaChat chat, Row[] agents)
        {
            if (agents == null || chat == null || chat.HomeId != null || GuidText(chat.Id) == null ||
                string.IsNullOrWhiteSpace(chat.Title) || string.IsNullOrEmpty(chat.Worktree) ||
                chat.Worktree.StartsWith("folder:", StringComparison.Ordinal)) return false;
            Row[] candidates = agents.Where(r => r != null && (r.worktreeId == chat.Worktree ||
                r.orcaSessionId == chat.Id || (r.kind == "chat" && (r.title ?? "").Trim() == chat.Title))).ToArray();
            return candidates.Length == 1 && Listed(candidates[0], chat);
        }

        internal static string LocalSelector(OrcaChat chat, Worktree[] trees)
        {
            if (trees == null || chat == null || string.IsNullOrEmpty(chat.Worktree) ||
                chat.Worktree.StartsWith("folder:", StringComparison.Ordinal)) return null;
            var found = trees.Where(w => w != null && w.id == chat.Worktree).ToArray();
            if (found.Length != 1) return null;
            var tree = found[0];
            string id = GuidText(tree.instanceId);
            if (id == null || tree.isArchived || tree.hostId != "local" || tree.identity == null ||
                tree.identity.executionHostId != "local" || tree.identity.key != "wt2:local:" + id ||
                trees.Count(w => w != null && w.identity != null && w.identity.key == tree.identity.key) != 1)
                return null;
            return "identity:wt2:local:" + id;
        }

        internal Worktree[] ProbeTrees()
        {
            try { return _query("worktree list").worktrees; }
            catch (IOException) { return null; }
            catch (TimeoutException) { return null; }
        }
        internal bool CanRoute(OrcaChat chat, Worktree[] trees)
        {
            return SoleChat(chat, _agents) && LocalSelector(chat, trees) != null;
        }

        internal bool SoleLocalChat(OrcaChat chat)
        {
            return SoleChat(chat, _agents);
        }

        internal bool ActivateSoleChat(OrcaChat chat, Func<bool> foreground, Func<bool> tabActive)
        {
            if (chat == null || chat.HomeId != null || string.IsNullOrEmpty(chat.Worktree) ||
                chat.Worktree.StartsWith("folder:", StringComparison.Ordinal) || !foreground()) return false;
            string selector = LocalSelector(chat, _query("worktree list").worktrees);
            if (selector == null || !foreground()) return false;
            // Orca's CLI 'active' selector resolves the caller's directory.
            // Use the actual tab, then the exact activation receipt and a fresh
            // session inventory. The caller also verifies the resulting tab.
            if (!SoleChat(chat, _query("agent list").agents) || !foreground()) return false;
            if (tabActive()) return foreground();
            if (!foreground()) return false;
            var receipt = _query("worktree activate --worktree " + selector);
            return receipt.activated && receipt.worktreeId == chat.Worktree && foreground() &&
                SoleChat(chat, _query("agent list").agents) && foreground();
        }

        internal List<OrcaChat> Read()
        {
            Row[] agents = _query("agent list").agents;
            if (agents == null) throw new InvalidDataException("Missing Orca agent list.");
            _agents = agents;
            var chats = new List<OrcaChat>();
            foreach (Row row in agents)
            {
                Guid id;
                if (row == null || row.kind != "chat" || (row.hostId != null && row.hostId != "local") ||
                    !Guid.TryParseExact(row.orcaSessionId, "D", out id) || id == Guid.Empty ||
                    string.IsNullOrWhiteSpace(row.title) || !Eligible(row.worktreeId)) continue;
                chats.Add(new OrcaChat { Id = id.ToString("D"), Title = row.title.Trim(), Repo = row.repo ?? "",
                    Workspace = row.workspace ?? "", Worktree = row.worktreeId, Agent = row.agent ?? "",
                    Updated = row.updatedAt, State = StateOf(row.state) });
            }
            return chats.GroupBy(c => c.Id).Select(g => g.OrderByDescending(c => c.Updated).First())
                .OrderByDescending(c => c.Updated).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        }

        private static string GuidText(string value)
        {
            Guid id;
            return Guid.TryParseExact(value, "D", out id) && id != Guid.Empty ? id.ToString("D") : null;
        }

        private string HomeFor(string id)
        {
            if (GuidText(id) != id || id == null) return null;
            var homes = _query("bot chats --bot " + id).chats;
            if (homes == null) return null;
            var open = homes.Where(c => c != null && c.home && !c.closed).ToArray();
            return open.Length == 1 ? GuidText(open[0].id) : null;
        }

        internal List<OrcaChat> ReadBots()
        {
            var bots = _query("bot list").bots;
            if (bots == null) throw new InvalidDataException("Missing local bot list.");
            if (++_refreshHomes >= 12) { _refreshHomes = 0; _homes.Clear(); }
            var result = new List<OrcaChat>();
            var names = new Dictionary<string, string>();
            foreach (var bot in bots)
            {
                string id = bot == null ? null : GuidText(bot.id);
                if (id == null || string.IsNullOrWhiteSpace(bot.name) || names.ContainsKey(id)) continue;
                names.Add(id, bot.name.Trim());
                string home;
                if (!_homes.TryGetValue(id, out home) || !_agents.Any(r => r != null && r.orcaSessionId == home))
                {
                    home = HomeFor(id);
                    if (home == null) continue;
                    _homes[id] = home;
                }
                var matches = _agents.Where(r => r != null && r.kind == "chat" && r.orcaSessionId == home &&
                    (r.hostId == null || r.hostId == "local")).ToArray();
                if (matches.Length != 1) continue;
                var row = matches[0];
                bool normal;
                if (string.IsNullOrEmpty(row.worktreeId) || !_folders.TryGetValue(row.worktreeId, out normal) || normal) continue;
                result.Add(new OrcaChat { Id = id, HomeId = home, Title = bot.name.Trim(), Worktree = row.worktreeId,
                    Agent = row.agent, Updated = row.updatedAt, State = StateOf(row.state) });
            }
            BotNames = names;
            return result;
        }

        // Revalidate the exact open Home Chat at dispatch. A display name, a
        // closed chat or a newly replaced Home Chat can never be the target.
        internal bool OpenBot(OrcaChat bot, Func<bool> prepare)
        {
            if (bot == null || GuidText(bot.HomeId) == null || HomeFor(bot.Id) != bot.HomeId || !prepare()) return false;
            _query("bot chats open " + bot.HomeId + " --bot " + bot.Id + " --focus");
            return true;
        }
    }
}
