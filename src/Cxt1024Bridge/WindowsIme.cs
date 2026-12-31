using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace Cxt1024Bridge
{
    internal static class WindowsIme
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct GuiInfo
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, Move, Caret;
            public int Left, Top, Right, Bottom;
        }
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
        [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[] list);
        [DllImport("imm32.dll")] private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }
        internal static bool OwnsPoint(IntPtr window, Point point)
        { return GetAncestor(WindowFromPoint(point), 2) == window; }

        internal static bool InWindow(IntPtr window, Point p, Point q)
        {
            Rect r;
            return GetWindowRect(window, out r) &&
                WindowsInputService.CanClick(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom), p, q) &&
                OwnsPoint(window, p) && OwnsPoint(window, q);
        }
        internal static bool PasswordEdit(IntPtr focus)
        {
            return WindowClass(focus).IndexOf("Edit", StringComparison.OrdinalIgnoreCase) >= 0 &&
                (GetWindowLong(focus, -16) & 0x20) != 0;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(
            IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint milliseconds, out IntPtr result);

        internal static string WindowClass(IntPtr window)
        {
            var text = new StringBuilder(256);
            GetClassName(window, text, text.Capacity);
            return text.ToString();
        }

        internal static IntPtr Focus(IntPtr window)
        {
            var g = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
            if (!GetGUIThreadInfo(0, ref g) || g.Active != window) return IntPtr.Zero;
            return g.Focus == IntPtr.Zero ? window : g.Focus;
        }

        private static bool Control(IntPtr ime, int command, int value, out int result)
        {
            result = 0;
            IntPtr reply;
            if (ime == IntPtr.Zero || SendMessageTimeout(ime, 0x0283, (IntPtr)command, (IntPtr)value,
                0x22, 55, out reply) == IntPtr.Zero) return false;
            result = unchecked((int)reply.ToInt64());
            return true;
        }

        private static int Language(IntPtr layout) { return (int)(layout.ToInt64() & 65535); }

        // Never load a layout on the user's behalf. Prefer the current Chinese IME.
        internal static IntPtr Choose(IntPtr current, IntPtr[] layouts, ref int mode)
        {
            if (mode == 3)
            {
                if (Language(current) == 0x409) return current;
                foreach (IntPtr item in layouts) if (Language(item) == 0x409) return item;
                mode = 2;
            }
            if (Language(current) == 0x804) return current;
            foreach (IntPtr item in layouts) if (Language(item) == 0x804) return item;
            return IntPtr.Zero;
        }

        // 0 = unavailable. An unreadable IME must not be reported as English.
        internal static int Read(IntPtr focus)
        {
            if (focus == IntPtr.Zero) return 0;
            uint pid;
            uint thread = NativeMethods.GetWindowThreadProcessId(focus, out pid);
            if (thread == 0) return 0;
            int language = Language(GetKeyboardLayout(thread));
            if (language == 0x409) return 3;
            if (language != 0x804) return 0;
            IntPtr ime = ImmGetDefaultIMEWnd(focus);
            int open, conversion;
            if (!Control(ime, 5, 0, out open)) return 0;
            if (open == 0) return 2;
            if (!Control(ime, 1, 0, out conversion)) return 0;
            return (conversion & 1) == 1 ? 1 : 2;
        }

        internal static int ActionMode(int requested, int observed, int rule)
        {
            if (requested == 6) return rule;
            if (requested == 4 || requested == 5)
                return observed == 0 ? 0 : observed == 1 ? requested - 2 : 1;
            return requested;
        }

        // Called only on the input-method worker. Re-check both focus and the
        // activation token before each write, including after a slow target.
        internal static int Apply(IntPtr target, int requested, Func<bool> current)
        {
            uint pid;
            uint thread = NativeMethods.GetWindowThreadProcessId(target, out pid);
            if (thread == 0 || !current()) return 0;
            var layouts = new IntPtr[Math.Min(256, Math.Max(0, GetKeyboardLayoutList(0, null)))];
            GetKeyboardLayoutList(layouts.Length, layouts);
            IntPtr layout = GetKeyboardLayout(thread);
            IntPtr desired = Choose(layout, layouts, ref requested);
            if (desired == IntPtr.Zero) return 0;
            if (layout != desired)
            {
                IntPtr unused;
                if (!current() || SendMessageTimeout(target, 0x50, IntPtr.Zero, desired, 0x22, 90, out unused) == IntPtr.Zero)
                    return 0;
                if (GetKeyboardLayout(thread) != desired) return 0;
            }
            if (requested == 3) return 3;
            IntPtr ime = ImmGetDefaultIMEWnd(target);
            int conversion, ignored;
            if (!current() || !Control(ime, 1, 0, out conversion)) return 0;
            int native = requested == 1 ? 1 : 0;
            if (!current() || !Control(ime, 2, (conversion & ~1) | native, out ignored)) return 0;
            if (!current() || !Control(ime, 6, native, out ignored)) return 0;
            return requested;
        }
    }
}
