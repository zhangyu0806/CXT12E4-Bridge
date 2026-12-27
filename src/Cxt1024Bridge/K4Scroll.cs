using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Cxt1024Bridge
{
    // The keyboard releases RightCtrl after each detent, but the next detent
    // may already be down by the time the dispatcher finishes checking focus.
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

        // Dia uses a WinUI top-level window. WindowFromPhysicalPoint can hit
        // the XAML overlay even when the pointer is over the embedded web page.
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
