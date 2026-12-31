using System;
using System.Drawing;
using System.Globalization;

namespace Cxt1024Bridge
{
    // Transient key state on KeyboardHook's thread. No event history or typed
    // string is retained: only a finite prefix of "sj" / "err" can advance.
    internal sealed class PersonalKeys
    {
        internal const int Caps = 0x14, Shift = 1, Ctrl = 2, Alt = 4, Win = 8;
        internal const int Drop = -1, Click = -2, RightClick = -3, SelectEnd = -4,
            Wsl = -5, Time = -6, NotionClick = -7, ToggleCaps = -8, ExpandTime = -9, ExpandErr = -10;
        internal const int ShiftAction = 256;
        private const int Boundary = 0, S = 1, Sj = 2, E = 3, Er = 4, Err = 5, Word = 6;
        private int _prefix, _prefixTime, _shift, _shiftTime;
        private IntPtr _prefixFocus;
        private Point _pointer;
        private int _mouseRevision;
        private bool _caps;
        private readonly int[] _owned = new int[256];
        private object _context;

        internal void BreakSequence()
        {
            _shift = 0;
            _prefix = Boundary;
        }

        // Cancel pending expansions and Shift taps when the pointer moves
        // or a button press is observed, even within the same browser editor.
        internal void ObservePointer(Point pointer, int revision)
        {
            if (_mouseRevision != revision || _pointer != pointer) BreakSequence();
            _pointer = pointer;
            _mouseRevision = revision;
        }

        internal void PassThrough(int key) { _owned[key] = 0; }

        internal static int CapsTarget(int key)
        {
            if (key >= Vk.One && key <= Vk.Nine) return Vk.F1 + key - Vk.One;
            switch (key)
            {
                case Vk.Zero: return Vk.F10;
                case Vk.OemMinus: return Vk.F11;
                case Vk.OemPlus: return Vk.F12;
                case Vk.Escape: return 0xC0;
                case Vk.PageUp: return Vk.Home;
                case Vk.PageDown: return Vk.End;
                default: return 0;
            }
        }

        private static int AltTarget(int key)
        {
            switch (key)
            {
                case Vk.H: return Vk.Left;
                case Vk.J: return Vk.Down;
                case Vk.K: return Vk.Up;
                case Vk.L: return Vk.Right;
                case Vk.M: return Vk.PageUp;
                case Vk.OemSlash: return Vk.PageDown;
                case Vk.U: return Vk.Back;
                case Vk.OemComma: return Vk.Home;
                case Vk.OemPeriod: return Vk.End;
                case Vk.I: return Vk.Delete;
                case Vk.P: return SelectEnd;
                case Vk.Nine: return Click;
                case Vk.Zero: return RightClick;
                default: return 0;
            }
        }

        internal static string WslPath(string value)
        {
            string path = value.Replace('\\','/');
            if (path.Length >= 3 && path[1] == ':' && path[2] == '/' &&
                ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')))
                path = "/mnt/" + char.ToLowerInvariant(path[0]) + path.Substring(2);
            return path;
        }
        internal static string Timestamp(DateTime when)
        { return when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }

        private int Expand(int key, int tick, IntPtr focus)
        {
            if (_prefixFocus != focus || unchecked((uint)(tick - _prefixTime)) > 2000u) _prefix = Boundary;
            _prefixFocus = focus; _prefixTime = tick;
            if (key == Vk.Space || key == Vk.Tab || key == Vk.Enter || key == Vk.OemPeriod ||
                key == Vk.OemComma || key == Vk.OemSlash || key == Vk.OemSemicolon ||
                key == Vk.OemMinus || key == Vk.OemOpenBrackets || key == Vk.OemCloseBrackets ||
                key == Vk.OemPipe || key == 0xDE)
            {
                int action = _prefix == Sj ? ExpandTime : _prefix == Err ? ExpandErr : 0;
                _prefix = Boundary;
                return action;
            }
            if (key == Vk.S && _prefix == Boundary) _prefix = S;
            else if (key == Vk.J && _prefix == S) _prefix = Sj;
            else if (key == Vk.E && _prefix == Boundary) _prefix = E;
            else if (key == Vk.R && _prefix == E) _prefix = Er;
            else if (key == Vk.R && _prefix == Er) _prefix = Err;
            else _prefix = (key >= Vk.A && key <= Vk.Z) || (key >= Vk.Zero && key <= Vk.Nine) || key == Vk.Back ? Word : Boundary;
            return 0;
        }

        // 0 passes through. A Shift action also passes through. Every swallowed
        // down owns its up through focus changes, reconfiguration and suspension.
        internal int Translate(object context, WindowsInputOptions options, int key, bool down,
            int modifiers, bool notion, bool latin, int tick, IntPtr focus)
        {
            if (key <= 0 || key >= 256) return 0;
            if (context != _context)
            {
                _context = context; _caps = false; BreakSequence();
                for (int i = 0; i < _owned.Length; i++) if (_owned[i] != 0) _owned[i] = Drop;
            }
            if (!down)
            {
                if (key == Caps) _caps = false;
                if (_owned[key] != 0) { _owned[key] = 0; return Drop; }
                if (options != null && _shift == key)
                {
                    _shift = 0;
                    int mode = key == Vk.LeftShift ? options.LeftShift : options.RightShift;
                    if (mode != 0 && (modifiers & ~Shift) == 0 && unchecked((uint)(tick - _shiftTime)) < 700)
                        return ShiftAction + mode;
                }
                return 0;
            }
            if (options == null) return _owned[key];
            if (_shift != key) _shift = 0;
            if (_owned[key] != 0)
            {
                int held = _owned[key];
                if (held == Drop || (held < 0 && held != SelectEnd)) return Drop;
                if (CapsTarget(key) == held && _caps) return held;
                return modifiers == Alt && AltTarget(key) == held ? held : Drop;
            }
            if (key == Vk.LeftShift || key == Vk.RightShift)
            {
                if (modifiers == 0 && !_caps && _shift == 0) { _shift = key; _shiftTime = tick; }
                _prefix = Boundary;
                return 0;
            }
            int action = 0;
            if (options.CapsKeys && key == Caps)
            {
                _caps = modifiers != Shift;
                action = _caps ? Drop : ToggleCaps;
            }
            else if (_caps) action = CapsTarget(key);
            else if (options.AltKeys && modifiers == Alt) action = AltTarget(key);
            else if (options.TextKeys && key == Vk.L && modifiers == (Ctrl|Shift|Alt)) action = Wsl;
            else if (options.TextKeys && key == Vk.L && modifiers == (Ctrl|Shift|Win)) action = Time;
            else if (options.Notion && notion && key == Vk.P && modifiers == (Ctrl|Shift|Alt|Win)) action = NotionClick;
            else if (options.TextKeys && latin && focus != IntPtr.Zero && modifiers == 0)
                action = Expand(key, tick, focus);
            else _prefix = Boundary;
            if (action != 0 || _caps || modifiers != 0) _prefix = Boundary;
            _owned[key] = action;
            return action;
        }
    }
}
