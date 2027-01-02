using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace Cxt1024Bridge
{
    // Measure speed at receipt. The UI thread can take longer than a detent,
    // and its timing must not determine how fast the user turned the dial.
    internal sealed class OrcaScrollSpeed
    {
        private static readonly int[] Gains = { 1, 2, 4, 7, 10 };
        private int _stage, _layer, _last;
        private IntPtr _window;
        private long _generation, _content;
        private EncoderGesture _gesture;

        internal int Receive(int now, int layer, EncoderGesture gesture, IntPtr window, long generation, long content)
        {
            uint gap = unchecked((uint)(now - _last));
            int limit = gap <= 60 ? 4 : gap <= 100 ? 2 : gap < 180 ? 1 : 0;
            bool same = layer == _layer && window == _window && generation == _generation &&
                content == _content && gesture == _gesture && gesture != EncoderGesture.Press;
            _stage = same ? Math.Min(_stage + 1, limit) : 0;
            _last = now;
            _layer = layer;
            _window = window;
            _generation = generation;
            _content = content;
            _gesture = gesture;
            return Gains[_stage];
        }
    }

    // JS_21/JS_22 detents do not generate Ctrl. Still guard against the user's
    // real modifiers, other encoders and pre-upgrade RightCtrl layouts.
    internal static class K4Scroll
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Point { internal int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPhysicalPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);

        internal static bool ControlDown()
        {
            return NativeMethods.GetAsyncKeyState(Vk.Control) < 0 ||
                NativeMethods.GetAsyncKeyState(Vk.LeftControl) < 0 ||
                NativeMethods.GetAsyncKeyState(Vk.RightControl) < 0;
        }

        internal static int WheelParam(int delta) { return unchecked((int)(short)delta << 16); }
        internal static int PointParam(int x, int y) { return unchecked((ushort)x | (y << 16)); }

        private static bool ChromiumHost(IntPtr window)
        {
            var name = new StringBuilder(64);
            return GetClassName(window, name, name.Capacity) > 0 &&
                name.ToString().StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal);
        }

        // Embedded Chromium views in non-Dia browsers may be child windows.
        internal static IntPtr PageAt(IntPtr root, int x, int y)
        {
            if (ChromiumHost(root)) return root;
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (previous == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                uint owner;
                NativeMethods.GetWindowThreadProcessId(root, out owner);
                IntPtr page = IntPtr.Zero;
                NativeMethods.EnumChildWindows(root, delegate(IntPtr child, IntPtr unused)
                {
                    Rect rect;
                    uint pid;
                    if (IsWindowVisible(child) && ChromiumHost(child) &&
                        NativeMethods.GetWindowThreadProcessId(child, out pid) != 0 && pid == owner &&
                        GetWindowRect(child, out rect) && x >= rect.Left && x < rect.Right &&
                        y >= rect.Top && y < rect.Bottom)
                    {
                        page = child;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
                return page;
            }
            finally { SetThreadDpiAwarenessContext(previous); }
        }

        internal static bool Browser(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "dia": case "chrome": case "msedge": case "vivaldi":
                case "brave": case "ego": case "opera": case "arc": return true;
                default: return false;
            }
        }

        // Dia hosts the page behind a WinUI input surface. Posting a wheel
        // directly to Chrome_WidgetWin_1 can succeed without scrolling anything.
        // Use the native mouse path only for an unchanged Dia hover target.
        internal static IntPtr DiaAtPointer()
        {
            Point pt;
            if (!GetPhysicalCursorPos(out pt)) return IntPtr.Zero;
            IntPtr root = GetAncestor(WindowFromPhysicalPoint(pt), 2);
            return root != IntPtr.Zero &&
                string.Equals(ForegroundResolver.Capture(root).ProcessName, "Dia", StringComparison.OrdinalIgnoreCase)
                ? root : IntPtr.Zero;
        }

        internal static bool StillOver(IntPtr window)
        {
            Point pt;
            return window != IntPtr.Zero && GetPhysicalCursorPos(out pt) &&
                GetAncestor(WindowFromPhysicalPoint(pt), 2) == window;
        }

        internal static bool ScrollDia(IntPtr window, int delta, Func<bool> fresh)
        {
            return NativeTurn(delta, () => fresh() && StillOver(window), ControlDown,
                MonotonicMilliseconds, () => Thread.Sleep(1), InputSender.VerticalWheel);
        }

        internal static AutomationElement OrcaConversation(IntPtr window)
        {
            if (window == IntPtr.Zero || window != OrcaDesktop.Window()) return null;
            var rows = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group),
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
                new OrCondition(new PropertyCondition(AutomationElement.NameProperty, "对话"),
                    new PropertyCondition(AutomationElement.NameProperty, "Conversation"))));
            return rows.Count == 1 ? rows[0] : null;
        }

        // UIA measures the viewport against total content but the position
        // against the scrollable remainder. One unit moves 2% of a viewport.
        internal static bool OrcaTarget(double position, double view, int delta, out double target)
        {
            target = position;
            if (!(position >= 0 && position <= 100 && view > 0 && view < 100) || delta == 0) return false;
            double distance = (delta / 120.0) * 2.0 * view / (100.0 - view);
            target = Math.Max(0.0, Math.Min(100.0, position - distance));
            return true;
        }

        // The hardware K4 should scroll the same conversation as K4 press.
        // Never fall through to a global wheel over a sidebar or another app.
        internal static bool ScrollOrca(IntPtr window, int delta, Func<bool> current)
        {
            if (delta == 0 || !current()) return false;
            var conversation = OrcaConversation(window);
            if (conversation == null || !current()) return false;
            object pattern;
            if (conversation.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern))
            {
                var scroll = (ScrollPattern)pattern;
                double position = scroll.Current.VerticalScrollPercent;
                double view = scroll.Current.VerticalViewSize;
                double target;
                if (scroll.Current.VerticallyScrollable && OrcaTarget(position, view, delta, out target))
                {
                    // Orca can collapse consecutive SmallIncrement calls into
                    // a single step. Send the entire distance in one update.
                    if (target == position) return true;
                    for (int attempt = 0; attempt < 2 && current(); attempt++)
                    {
                        scroll.SetScrollPercent(ScrollPattern.NoScroll, target);
                        // The renderer commits on a later frame. Do not base
                        // the next batch on the old offset. Retry only the
                        // same absolute target if the frame never moved.
                        for (int frame = 0; frame < 8 && current(); frame++)
                        {
                            Thread.Sleep(8);
                            if (scroll.Current.VerticalScrollPercent != position) return true;
                        }
                        if (scroll.Current.VerticalViewSize != view || conversation.Current.IsOffscreen) break;
                    }
                    return false;
                }
            }
            var bounds = conversation.Current.BoundingRectangle;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return false;
            int x = (int)(bounds.Left + bounds.Width / 2), y = (int)(bounds.Top + bounds.Height / 2);
            if (x < short.MinValue || x > short.MaxValue || y < short.MinValue || y > short.MaxValue) return false;
            return Post(PageAt(window, x, y), delta, x, y, current, ControlDown, PostPhysical);
        }

        internal static bool NativeTurn(int delta, Func<bool> current, Func<bool> down,
            Func<int> clock, Action pause, Action<int> send)
        {
            // Wait for a continuous quiet interval, including when the marker
            // for the next detent arrives during the wait. Do not release Ctrl
            // on behalf of the main keyboard or send a second fallback event.
            if (delta == 0 || !Ready(current, down, clock, pause) || !current() || down()) return false;
            send(delta);
            return true;
        }

        // A recognized browser never falls through to a global mouse injection,
        // including when its surface disappears or Windows rejects the message.
        internal static bool TryBrowser(int delta, Func<bool> current)
        {
            Point pt;
            if (!GetPhysicalCursorPos(out pt)) return true;
            IntPtr root = GetAncestor(WindowFromPhysicalPoint(pt), 2); // GA_ROOT
            if (root == IntPtr.Zero) return true;
            string name = ForegroundResolver.Capture(root).ProcessName;
            if (string.IsNullOrEmpty(name)) return true;
            if (!Browser(name)) return false;
            if (string.Equals(name, "Dia", StringComparison.OrdinalIgnoreCase))
            {
                ScrollDia(root, delta, current);
                return true;
            }
            IntPtr page = PageAt(root, pt.X, pt.Y);
            if (page == IntPtr.Zero || pt.X < short.MinValue || pt.X > short.MaxValue ||
                pt.Y < short.MinValue || pt.Y > short.MaxValue) return true;
            if (!Ready(current, ControlDown, MonotonicMilliseconds, () => Thread.Sleep(1)))
                return true;
            if (GetAncestor(WindowFromPhysicalPoint(pt), 2) != root || GetAncestor(page, 2) != root)
                return true;
            Post(page, delta, pt.X, pt.Y, current, ControlDown, PostPhysical);
            return true;
        }

        private static int MonotonicMilliseconds()
        {
            return unchecked((int)(long)(WindowsControllerClock.Now * 1000));
        }

        // PostMessage itself virtualizes wheel coordinates when the sender is
        // DPI-unaware. Keep them in physical screen pixels through delivery.
        internal static bool PostPhysical(IntPtr window, uint message, IntPtr wheel, IntPtr point)
        {
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (previous == IntPtr.Zero) return false;
            try { return !ControlDown() && NativeMethods.PostMessage(window, message, wheel, point); }
            finally { SetThreadDpiAwarenessContext(previous); }
        }

        // Never inject a Ctrl-up. The physical modifier may belong to the main keyboard.
        internal static bool Ready(Func<bool> current, Func<bool> down, Func<int> clock, Action pause)
        {
            int start = clock(), upSince = start;
            while (current())
            {
                int now = clock();
                if (unchecked((uint)(now - start)) >= 60u) return false;
                if (down()) upSince = now;
                else if (unchecked((uint)(now - upSince)) >= 6u) return true;
                pause();
            }
            return false;
        }

        internal static bool Post(IntPtr page, int delta, int x, int y, Func<bool> current,
            Func<bool> down, Func<IntPtr, uint, IntPtr, IntPtr, bool> post)
        {
            // Low word is zero (in particular MK_CONTROL is clear).
            return page != IntPtr.Zero && current() && !down() &&
                post(page, NativeMethods.WmMouseWheel, new IntPtr(WheelParam(delta)), new IntPtr(PointParam(x, y)));
        }
    }
}
