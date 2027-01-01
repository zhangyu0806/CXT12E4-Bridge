using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Cxt1024Bridge
{
    internal sealed class OrcaSlots
    {
        // Keep the 18 existing chat identities for the chooser and K2.
        // Bot identities live separately and never reuse an ordinary chat slot.
        internal const int DigitCount = 10;
        internal const int Count = 18, BotCount = 8, FirstBot = Count + 1;
        private readonly string[] _ids;
        private readonly bool _bots;
        private readonly Dictionary<string, long> _read = new Dictionary<string, long>();
        private readonly Dictionary<string, long> _completed = new Dictionary<string, long>();
        private readonly HashSet<string> _sidebarUnread = new HashSet<string>();
        internal OrcaChat[] Items;

        internal OrcaSlots(string[] saved, bool bots = false)
        {
            _bots = bots;
            _ids = new string[bots ? BotCount : Count];
            Items = new OrcaChat[_ids.Length];
            if (saved == null || (bots ? saved.Length != BotCount :
                saved.Length != Count && saved.Length != 17 && saved.Length != 9 && saved.Length != 8)) return;
            for (int i = 0; i < saved.Length; i++)
            {
                Guid id;
                if (Guid.TryParseExact(saved[i], "D", out id) && !_ids.Contains(id.ToString("D")))
                    _ids[i] = id.ToString("D");
            }
        }

        internal string[] Ids() { return (string[])_ids.Clone(); }

        internal void Update(List<OrcaChat> chats, List<OrcaDesktop.Entry> rows, string[] pins = null, bool reset = false)
        {
            // Reorder only when a chat actually enters/leaves the most recent set.
            // Preserve continuing identities even when a new turn changes their recency.
            var next = new OrcaChat[_ids.Length];
            if (_bots)
            {
                var ids = OrcaBotOrder.Resolve(pins ?? new string[BotCount], reset ? new string[BotCount] : _ids,
                    chats.Select(c => c.Id));
                for (int i = 0; i < next.Length; i++)
                    if (ids[i] != null) next[i] = chats.Find(c => c.Id == ids[i]);
            }
            else
            {
                var recent = chats.Take(_ids.Length).ToList();
                for (int i = 0; i < next.Length; i++)
                {
                    var existing = recent.Find(c => c.Id == _ids[i]);
                    if (existing != null) { next[i] = existing; recent.Remove(existing); }
                }
                foreach (var chat in recent) next[Array.IndexOf(next, null)] = chat;
            }
            for (int i = 0; i < next.Length; i++)
            {
                var chat = next[i];
                _ids[i] = chat == null ? null : chat.Id;
                if (chat == null) continue;
                if (chat.State != AiTaskState.Completed)
                {
                    _completed.Remove(chat.Id); _read.Remove(chat.Id);
                    _sidebarUnread.Remove(chat.Id);
                    continue;
                }
                var old = Items.FirstOrDefault(c => c != null && c.Identity == chat.Identity);
                var row = _bots ? null : OrcaDesktop.Unique(rows, chats, chat);
                // Opening an existing chat can change updatedAt by a millisecond.
                // Only a turn transition or Orca's actual unread badge creates green.
                if (old != null && old.State == AiTaskState.Completed && Math.Abs(chat.Updated - old.Updated) <= 2)
                    chat.Updated = old.Updated;
                if (old != null && old.State != AiTaskState.Completed)
                    _completed[chat.Id] = chat.Updated;
                if (row != null)
                {
                    if (row.Unread)
                    {
                        _sidebarUnread.Add(chat.Id);
                        _completed[chat.Id] = chat.Updated;
                    }
                    else if (_sidebarUnread.Remove(chat.Id))
                        _read[chat.Id] = chat.Updated;
                }
            }
            foreach (string id in _read.Keys.Where(k => !_ids.Contains(k)).ToArray()) _read.Remove(id);
            foreach (string id in _completed.Keys.Where(k => !_ids.Contains(k)).ToArray()) _completed.Remove(id);
            _sidebarUnread.RemoveWhere(k => !_ids.Contains(k));
            Items = next;
        }

        internal void Acknowledge(OrcaChat selected)
        {
            if (selected.State == AiTaskState.Completed &&
                Items.Any(c => c != null && c.Identity == selected.Identity && c.Updated == selected.Updated && c.State == AiTaskState.Completed))
                _read[selected.Id] = selected.Updated;
        }

        internal List<TerminalSessionStatusSlot> Snapshot()
        {
            var slots = new List<TerminalSessionStatusSlot>();
            for (int i = 0; i < Items.Length; i++)
            {
                OrcaChat chat = Items[i];
                if (chat == null) continue;
                AiTaskState state = chat.State;
                long revision;
                if (state == AiTaskState.Completed &&
                    (!_completed.TryGetValue(chat.Id, out revision) || revision != chat.Updated ||
                     (_read.TryGetValue(chat.Id, out revision) && revision == chat.Updated)))
                    state = AiTaskState.Idle;
                slots.Add(new TerminalSessionStatusSlot { Slot = i + (_bots ? FirstBot : 1), Present = true, State = state,
                    SessionId = chat.Id, SessionIdentity = chat.Identity, SessionName = (_bots ? "Bot " : "对话 ") + (i + 1).ToString("00") + "  " +
                    (string.IsNullOrEmpty(chat.Repo) ? "" : chat.Repo + " · ") + chat.Title });
            }
            return slots;
        }
    }

    internal sealed class OrcaSessions : IDisposable
    {
        private readonly object _gate = new object();
        private readonly OrcaCatalog _catalog = new OrcaCatalog();
        private readonly OrcaSlots _slots;
        private readonly OrcaSlots _bots;
        private readonly string _botPath;
        private readonly string _orderPath;
        private string[] _pins;
        private bool _orderError;
        private List<OrcaChat> _availableBots = new List<OrcaChat>();
        private Dictionary<string,string> _botNames = new Dictionary<string,string>();
        private bool _botsLive;
        private readonly string _path;
        private readonly Action<IList<TerminalSessionStatusSlot>> _publish;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private readonly Thread _thread;
        private List<OrcaChat> _chats = new List<OrcaChat>();
        private bool _live;
        private string _lastDisplay;
        private int _failures;

        internal OrcaSessions(Action<IList<TerminalSessionStatusSlot>> publish)
        {
            _publish = publish;
            _path = Path.Combine(Path.GetDirectoryName(Logger.LogPath), "orca-slots.txt");
            string[] saved = null;
            try { if (File.Exists(_path) && new FileInfo(_path).Length < 1024) saved = File.ReadAllLines(_path); }
            catch (Exception ex) { Logger.Warn("Orca slot restore: " + ex.GetType().Name); }
            _slots = new OrcaSlots(saved);
            _botPath = Path.Combine(Path.GetDirectoryName(Logger.LogPath), "orca-bot-slots.txt");
            saved = null;
            try { if (File.Exists(_botPath) && new FileInfo(_botPath).Length < 512) saved = File.ReadAllLines(_botPath); }
            catch (Exception ex) { Logger.Warn("Orca bot slot load: " + ex.GetType().Name); }
            _bots = new OrcaSlots(saved, true);
            _orderPath = Path.Combine(Path.GetDirectoryName(_botPath), "orca-bot-order.txt");
            try { _pins = OrcaBotOrder.Load(_orderPath); }
            catch (Exception ex)
            {
                _orderError = true;
                _pins = Enumerable.Repeat(OrcaBotOrder.Empty, OrcaSlots.BotCount).ToArray();
                Logger.Warn("Orca bot order invalid, keys reserved until reset: " + ex.GetType().Name);
            }
            _thread = new Thread(Poll) { IsBackground = true, Name = "Orca chat status" };
            _thread.Start();
        }

        internal OrcaBotOrder BotOrder()
        {
            lock (_gate) return new OrcaBotOrder(_pins, _bots.Ids(), _availableBots.Select(b => b.Id),
                _botNames, _live && _botsLive, _orderError);
        }

        internal void SaveBotOrder(OrcaBotOrder draft)
        {
            lock (_gate)
            {
                if (_stop.WaitOne(0)) throw new InvalidOperationException("Bridge 正在退出。");
                _pins = OrcaBotOrder.Save(_orderPath, draft.Pins);
                _orderError = false;
                UpdateBots(draft.Reset);
                Publish();
            }
        }

        // Poll and Save run under the same lock. A pending CLI read supplies new
        // status data only, never an old copy of the user's order.
        private void UpdateBots(bool reset)
        {
            var before = _bots.Ids();
            _bots.Update(_availableBots, null, _pins, reset);
            var ids = _bots.Ids();
            if (!before.SequenceEqual(ids))
                try { File.WriteAllLines(_botPath, ids); }
                catch (Exception ex) { Logger.Warn("Orca bot slot save: " + ex.GetType().Name); }
        }

        private void Poll()
        {
            int samples = 0;
            do
            {
                try
                {
                    IntPtr window = OrcaDesktop.Window();
                    if (window == IntPtr.Zero) throw new IOException("No Orca window.");
                    List<OrcaChat> chats = _catalog.Read();
                    if (_stop.WaitOne(0)) break;
                    List<OrcaChat> bots = null;
                    try { bots = _catalog.ReadBots(); }
                    catch (Exception ex) { if (_botsLive || _lastDisplay == null) Logger.Warn("Orca bot list unavailable: " + ex.GetType().Name); }
                    var rows = new List<OrcaDesktop.Entry>();
                    bool changed = !_live || !chats.Select(c => c.Id + c.State).SequenceEqual(_chats.Select(c => c.Id + c.State));
                    if (changed || ++samples >= 4)
                    {
                        samples = 0;
                        try { rows = OrcaDesktop.Rows(window); }
                        catch (Exception ex) { Logger.Warn("Orca sidebar not ready: " + ex.GetType().Name); }
                    }
                    lock (_gate)
                    {
                        if (_stop.WaitOne(0)) break;
                        var before = _slots.Ids();
                        _chats = chats;
                        _slots.Update(chats, rows);
                        _botsLive = bots != null;
                        if (_botsLive)
                        {
                            _availableBots = bots;
                            _botNames = _catalog.BotNames;
                            UpdateBots(false);
                        }
                        _live = true;
                        _failures = 0;
                        var ids = _slots.Ids();
                        if (!before.SequenceEqual(ids) || (_lastDisplay == null && chats.Count > 0))
                        {
                            try { File.WriteAllLines(_path, ids); }
                            catch (Exception ex) { Logger.Warn("Orca slot save: " + ex.GetType().Name); }
                        }
                        Publish();
                    }
                }
                catch (Exception ex)
                {
                    lock (_gate)
                    {
                        if (_stop.WaitOne(0)) break;
                        if (++_failures == 1) Logger.Warn("Orca inventory unavailable: " + ex.GetType().Name +
                            " (" + ex.HResult + ")" + (ex is IOException ? " " + ex.Message : ""));
                        _live = false;
                        if (_failures >= 2 || _lastDisplay == null) Publish();
                    }
                }
            } while (!_stop.WaitOne(_failures == 0 ? 2400 : Math.Min(_failures, 5) * 2200));
        }

        private void Publish()
        {
            var states = _live ? _slots.Snapshot() : new List<TerminalSessionStatusSlot>();
            if (_live && _botsLive) states.AddRange(_bots.Snapshot());
            string display = string.Join("|", states.Select(s => s.Slot + ":" + s.SessionIdentity + ":" + s.State + ":" + s.SessionName));
            if (_lastDisplay == display) return;
            _lastDisplay = display;
            _publish(states);
            Logger.Info("Orca chat LEDs: " + (states.Count == 0 ? "no assigned slots" :
                string.Join(", ", states.Select(s => (s.Slot >= OrcaSlots.FirstBot ?
                    "Bot" + (s.Slot - OrcaSlots.FirstBot + 1).ToString("00") : s.Slot.ToString("00")) + "=" + s.State))));
        }

        internal string Identity(int slot)
        {
            lock (_gate)
            {
                if (!_live || slot < 1 || slot >= OrcaSlots.FirstBot + OrcaSlots.BotCount) return null;
                var c = slot < OrcaSlots.FirstBot ? _slots.Items[slot - 1] :
                    _botsLive ? _bots.Items[slot - OrcaSlots.FirstBot] : null;
                return c == null ? null : c.Identity;
            }
        }

        internal bool FocusActive(string id, IntPtr origin)
        {
            OrcaChat target;
            lock (_gate)
            {
                if (!_live || id == null || id.StartsWith("bot:", StringComparison.Ordinal)) return false;
                target = _slots.Items.FirstOrDefault(c => c != null && c.Id == id);
                if (target == null || _chats.Count(c => c.Title == target.Title) != 1) return false;
            }
            return OrcaDesktop.FocusEditor(origin, target);
        }

        internal bool Open(string id, IntPtr origin, bool focus = false)
        {
            List<OrcaChat> chats;
            OrcaChat target;
            lock (_gate)
            {
                if (!_live || string.IsNullOrEmpty(id)) return false;
                chats = _chats;
                target = id.StartsWith("bot:", StringComparison.Ordinal)
                    ? (_botsLive ? _bots.Items.FirstOrDefault(c => c != null && c.Identity == id) : null)
                    : _slots.Items.FirstOrDefault(c => c != null && c.Id == id);
            }
            if (target == null) return false;
            try
            {
                if (target.HomeId != null)
                {
                    if (!_catalog.OpenBot(target, delegate {
                        var window = OrcaDesktop.Window();
                        return window != IntPtr.Zero && NativeMethods.GetForegroundWindow() == origin &&
                            (window == origin || ForegroundWindowActivator.Activate(window));
                    })) return false;
                }
                else if (!_catalog.StillListed(target) || !OrcaDesktop.Open(target, chats, origin, _catalog)) return false;
                lock (_gate)
                {
                    if (_stop.WaitOne(0)) return false;
                    (target.HomeId != null ? _bots : _slots).Acknowledge(target);
                    Publish();
                }
                Logger.Info(target.HomeId != null ? "Orca bot Home Chat opened via CLI." : "Orca chat switch verified.");
                if (focus && !OrcaDesktop.FocusEditor(OrcaDesktop.Window(), target))
                    Logger.Warn("Orca editor unavailable after verified switch.");
                return true;
            }
            catch (Exception ex) { Logger.Warn("Orca switch unavailable: " + ex.GetType().Name); return false; }
        }

        internal static int StepIndex(int count, int current, bool forward, int steps)
        {
            if (count <= 0 || current < -1 || current >= count || steps <= 0) return -1;
            // From a Bot or an unnumbered tab, the first detent lands on the
            // first (or last) chat. Further detents wrap in stable slot order.
            long start = current < 0 ? (forward ? -1 : 0) : current;
            return (int)((start + (forward ? steps : -steps) % count + count) % count);
        }

        internal bool Step(bool forward, IntPtr origin, int steps = 1)
        {
            OrcaChat[] items;
            lock (_gate)
            {
                if (!_live) return false;
                items = _slots.Items.Where(c => c != null).ToArray();
            }
            if (items.Length == 0 || steps <= 0 || origin == IntPtr.Zero || origin != OrcaDesktop.Window() ||
                NativeMethods.GetForegroundWindow() != origin) return false;
            int current = OrcaDesktop.ActiveIndex(origin, items);
            int next = StepIndex(items.Length, current, forward, steps);
            return next >= 0 && Open(items[next].Id, origin);
        }

        public void Dispose()
        {
            _stop.Set();
            if (_thread.Join(800)) _stop.Dispose();
        }
    }
}
