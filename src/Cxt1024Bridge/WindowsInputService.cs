using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    // One Windows desktop service for all boards, including use without a pad.
    // Device events remain the responsibility of the existing decoder and HID readers.
    internal sealed class WindowsInputService : IDisposable
    {
        private sealed class Session
        {
            internal IntPtr Window;
            internal int Pid;
            internal bool Notion;
            internal WindowsInputOptions Options;
            internal InputPolicy Policy;
            internal volatile int Observed;
            internal volatile int InputRevision;
            internal volatile int MouseRevision;
            internal Request Pending;
        }
        private sealed class Request
        {
            internal int Mode, Started, Revision;
            internal bool Automatic;
            internal IntPtr Focus;
        }
        internal static readonly string FilePath = Path.Combine(Path.GetDirectoryName(Logger.LogPath), "input.windows.json");
        private volatile Session _active;
        private WindowsInputOptions _options;
        private readonly PersonalKeys _keys = new PersonalKeys();
        private readonly Control _ui;
        private readonly Action<string> _tray;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly InputBadge _badge = new InputBadge();
        private int _busy, _lastPoll, _lastMode, _tipUntil;
        private bool _paused;
        private volatile bool _disposed;
        private string _notice;
        private int _noticeUntil;
        internal string LoadError { get; private set; }
        internal WindowsInputOptions Options { get { return _options; } }
        internal bool Paused { get { return _paused; } }

        internal WindowsInputService(Control ui, Action<string> tray)
        {
            _ui = ui; _tray = tray;
            try { _options = WindowsInputOptions.Load(FilePath); }
            catch (Exception ex)
            {
                _options = new WindowsInputOptions();
                LoadError = "输入功能已暂停，配置文件已保留。" + ex.Message;
            }
            _timer = new System.Windows.Forms.Timer { Interval = 65 };
            _timer.Tick += delegate { Tick(); };
        }

        internal void Save(WindowsInputOptions draft)
        {
            draft.Save(FilePath);
            _options = draft; LoadError = null;
            Pause(false);
        }
        internal void Pause(bool pause)
        {
            _paused = pause;
            Clear();
            Observe(ForegroundResolver.Capture(), ProcessId);
        }
        private static readonly int ProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;

        private void Clear()
        {
            _active = null; _timer.Stop(); _badge.Hide();
            _lastMode = -1; _notice = null; _tipUntil = 0;
            _tray("");
        }

        internal static bool Skip(string cls)
        {
            switch (cls)
            {
                case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd": case "NotifyIconOverflowWindow":
                case "MultitaskingViewFrame": case "TaskListThumbnailWnd": case "ForegroundStaging":
                case "tooltips_class32": case "#32768": return true;
                default: return false;
            }
        }

        internal void Observe(ForegroundInfo f, int ownPid)
        {
            if (_disposed || _paused || !_options.Active) return;
            if (f == null || f.Window == IntPtr.Zero || f.ProcessId == 0 || f.ProcessId == ownPid)
            {
                if (_active != null) Clear();
                return;
            }
            Session before = _active;
            if (before != null && f.Window == before.Window && f.ProcessId == before.Pid) return;
            if (NativeMethods.GetForegroundWindow() != f.Window) return;
            string cls = WindowsIme.WindowClass(f.Window);
            Clear();
            if (Skip(cls)) return;
            var next = new Session { Window = f.Window, Pid = f.ProcessId, Options = _options,
                Policy = _options.Resolve(f, cls), Notion = string.Equals(f.ProcessName, "Notion", StringComparison.OrdinalIgnoreCase) };
            if (_options.AutoSwitch && next.Policy.Mode != 0)
                next.Pending = new Request { Automatic = true, Mode = next.Policy.Mode, Started = Environment.TickCount };
            _active = next;
            _timer.Start();
            Poll(next);
        }

        internal void DeviceEdge() { _keys.BreakSequence(); }

        // The hook does no file, clipboard, UI Automation, sleep or IME messaging.
        // Synthetic input was filtered by KeyboardHook before this point.
        internal bool OnKey(int key, bool down, int tick)
        {
            Session s = _active;
            if (s != null && (s.Policy.NoHotkeys || NativeMethods.GetForegroundWindow() != s.Window)) s = null;
            var options = s == null ? null : s.Options;
            bool latin = s != null && options.TextKeys && (s.Observed == 2 || s.Observed == 3);
            int modifiers = s != null && (down || key == Vk.LeftShift || key == Vk.RightShift) ? InputSender.Modifiers() : 0;
            IntPtr focus = latin && down ? WindowsIme.Focus(s.Window) : IntPtr.Zero;
            if (s != null && (latin || key == Vk.LeftShift || key == Vk.RightShift))
                _keys.ObservePointer(Cursor.Position, s.MouseRevision);
            int action = _keys.Translate(s, options, key, down, modifiers, s != null && s.Notion, latin, tick, focus);
            if (s == null || action == PersonalKeys.Drop) return action != 0;
            if (down && key != Vk.LeftShift && key != Vk.RightShift)
                s.InputRevision = unchecked(s.InputRevision + 1);
            if (action == 0) return false;
            if (action > PersonalKeys.ShiftAction)
            {
                QueueMode(s, action - PersonalKeys.ShiftAction);
                return false;
            }
            if (action == PersonalKeys.Time || action == PersonalKeys.NotionClick || action == PersonalKeys.Wsl)
            {
                int revision = s.InputRevision;
                int mouseRevision = s.MouseRevision;
                Post(delegate {
                    if (s.InputRevision == revision && s.MouseRevision == mouseRevision)
                        Delayed(s, action, tick);
                });
                return true;
            }
            bool expand = action == PersonalKeys.ExpandErr || action == PersonalKeys.ExpandTime;
            if ((expand && (focus == IntPtr.Zero || focus != WindowsIme.Focus(s.Window) || WindowsIme.PasswordEdit(focus))) ||
                !Current(s))
            {
                _keys.PassThrough(key);
                return false;
            }
            try { InputSender.SendPersonal(action, key, modifiers == PersonalKeys.Alt && PersonalKeys.CapsTarget(key) != action); }
            catch { _keys.PassThrough(key); throw; }
            return true;
        }

        private void QueueMode(Session s, int mode)
        {
            if (s == null || s.Policy.NoHotkeys || !Current(s)) return;
            s.InputRevision = unchecked(s.InputRevision + 1);
            var request = new Request { Mode = mode, Started = Environment.TickCount, Revision = s.InputRevision,
                Focus = WindowsIme.Focus(s.Window) };
            Interlocked.Exchange(ref s.Pending, request);
        }

        private bool Current(Session s) { return !_disposed && s != null && _active == s && NativeMethods.GetForegroundWindow() == s.Window; }
        private void Post(Action action)
        {
            if (_disposed) return;
            try { _ui.BeginInvoke((Action)delegate { if (!_disposed) action(); }); }
            catch (InvalidOperationException) { }
        }
        private void Notice(string message)
        {
            _notice = message; _noticeUntil = unchecked(Environment.TickCount + 1600);
        }

        internal static bool CanClick(Rectangle area, Point origin, Point target)
        { return area.Contains(origin) && area.Contains(target); }

        private void Delayed(Session s, int action, int tick)
        {
            if (!Current(s) || unchecked((uint)(Environment.TickCount - tick)) > 500) return;
            if (action == PersonalKeys.Wsl)
            {
                try
                {
                    uint sequence = GetClipboardSequenceNumber();
                    string value = Clipboard.GetText();
                    string converted = PersonalKeys.WslPath(value);
                    if (value.Length == 0 || converted == value) { Notice("剪贴板没有需要转换的路径"); return; }
                    if (!Current(s) || GetClipboardSequenceNumber() != sequence) return;
                    Clipboard.SetText(converted); Notice("已转换为 WSL 路径");
                }
                catch (ExternalException) { Notice("剪贴板正忙，请重试"); }
                return;
            }
            IntPtr focus = WindowsIme.Focus(s.Window);
            Point origin = Cursor.Position, target = new Point(origin.X + 630, origin.Y + 410);
            bool clicked = false;
            int revision = s.InputRevision;
            int mouseRevision = s.MouseRevision;
            var wait = new System.Windows.Forms.Timer { Interval = 15 };
            wait.Tick += delegate
            {
                try
                {
                    if (!Current(s) || s.InputRevision != revision || s.MouseRevision != mouseRevision ||
                        unchecked((uint)(Environment.TickCount - tick)) >= 1600)
                    { wait.Dispose(); return; }
                    if (!clicked && InputSender.Modifiers() != 0) return;
                    if (action == PersonalKeys.Time)
                    {
                        if (focus != IntPtr.Zero && focus == WindowsIme.Focus(s.Window) && !WindowsIme.PasswordEdit(focus))
                            InputSender.TypeText(PersonalKeys.Timestamp(DateTime.Now));
                    }
                    else if (s.Notion && InputSender.Modifiers() == 0 && Cursor.Position == origin && WindowsIme.InWindow(s.Window, origin, target))
                    {
                        if (!clicked)
                        {
                            InputSender.Click(false); clicked = true; wait.Interval = 300; return;
                        }
                        Cursor.Position = target;
                        if (Current(s) && Cursor.Position == target && WindowsIme.OwnsPoint(s.Window, target)) InputSender.Click(false);
                    }
                }
                catch (Exception ex) { Logger.Warn("Personal shortcut cancelled: " + ex.GetType().Name); }
                wait.Dispose();
            };
            wait.Start();
        }
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

        private void Tick()
        {
            Session s = _active;
            if (!Current(s)) { _badge.Hide(); return; }
            if (InputSender.Held(1) || InputSender.Held(2) || InputSender.Held(4))
                s.MouseRevision = unchecked(s.MouseRevision + 1);
            int now = Environment.TickCount;
            if (s.Pending != null || unchecked((uint)(now - _lastPoll)) >= 180u) Poll(s);
            int mode = s.Observed;
            bool caps = Control.IsKeyLocked(Keys.CapsLock);
            int shown = mode + (caps ? 10 : 0);
            string label = (caps ? "A " : "") + (mode == 1 ? "中" : mode == 2 ? "英" : mode == 3 ? "EN" : "");
            if (_lastMode != shown)
            {
                _lastMode = shown;
                _tray(s.Options.Tray ? label.Trim() : "");
                _tipUntil = unchecked(now + s.Options.TipMilliseconds);
            }
            bool notice = _notice != null && unchecked(_noticeUntil - now) > 0;
            if (s.Policy.NoTip || (!notice && (mode == 0 || (!s.Options.Pointer && unchecked(_tipUntil - now) <= 0))))
                _badge.Hide();
            else _badge.Display(notice ? _notice : label, !notice && mode == 1);
        }

        private void Poll(Session s)
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            _lastPoll = Environment.TickCount;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (!Current(s)) return;
                    Request request = Interlocked.Exchange(ref s.Pending, null);
                    IntPtr focus = WindowsIme.Focus(s.Window);
                    int observed = WindowsIme.Read(focus);
                    if (request != null && Current(s))
                    {
                        int desired = WindowsIme.ActionMode(request.Mode, observed, s.Policy.Mode);
                        if (desired != 0)
                        {
                            if (request.Automatic && !s.Policy.NoRetry) Thread.Sleep(35);
                            if (focus == IntPtr.Zero) focus = WindowsIme.Focus(s.Window);
                            Func<bool> guard = delegate {
                                return Current(s) && request.Revision == s.InputRevision && focus != IntPtr.Zero &&
                                    (request.Focus == IntPtr.Zero || request.Focus == focus) && focus == WindowsIme.Focus(s.Window)
                                    && unchecked((uint)(Environment.TickCount - request.Started)) < 750u;
                            };
                            if (guard())
                            {
                                int reset = s.Options.ResetCaps;
                                if (!s.Policy.NoCaps && reset > 0 && Control.IsKeyLocked(Keys.CapsLock) != (reset == 2))
                                    InputSender.Tap(PersonalKeys.Caps);
                                int expected = WindowsIme.Apply(focus, desired, guard);
                                if (request.Automatic && !s.Policy.NoRetry && guard())
                                {
                                    Thread.Sleep(90);
                                    if (guard() && (expected == 0 || WindowsIme.Read(focus) != expected))
                                        WindowsIme.Apply(focus, desired, guard);
                                }
                                observed = WindowsIme.Read(focus);
                            }
                        }
                    }
                    if (Current(s)) s.Observed = observed;
                }
                catch (Exception ex) { Logger.Warn("Windows IME unavailable: " + ex.GetType().Name); }
                finally { Interlocked.Exchange(ref _busy, 0); }
            });
        }

        public void Dispose()
        {
            _disposed = true; _active = null;
            _timer.Dispose(); _badge.Dispose();
        }
    }
}
