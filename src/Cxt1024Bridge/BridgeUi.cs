using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    internal static class BridgeUi
    {
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        private static float _scale = 1;
        internal static float ScaleFor(int width, int height, float dpi)
        {
            // Some 4K installations report 100% scaling. Keep the visual size of
            // a 1080p layout without multiplying the Windows scale twice.
            float resolution = Math.Min(2f, Math.Min(width / 1920f, height / 1080f));
            return Math.Max(1f, Math.Max(dpi / 96f, resolution));
        }
        internal static void Initialize()
        {
            SetProcessDPIAware();
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                _scale = ScaleFor(screen.Width, screen.Height, g.DpiX);
            Logger.Info("Bridge UI display " + screen.Width + "x" + screen.Height + ", scale " + _scale.ToString("0.##"));
        }
        internal static int Px(int value) { return (int)Math.Round(value * _scale); }
        internal static Font TextFont(int pixels, FontStyle style = FontStyle.Regular)
        { return new Font("Microsoft YaHei UI", Px(pixels), style, GraphicsUnit.Pixel); }
        internal static void SizeWindow(Form form, int w, int h, int minWidth, int minHeight)
        {
            form.AutoScaleMode = AutoScaleMode.None;
            form.Font = TextFont(16);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            var limit = new Size(Math.Max(300,area.Width - Px(36)), Math.Max(250,area.Height - Px(70)));
            form.MinimumSize = new Size(Math.Min(limit.Width,Px(minWidth)), Math.Min(limit.Height,Px(minHeight)));
            form.ClientSize = new Size(Math.Min(limit.Width,Px(w)), Math.Min(limit.Height,Px(h)));
            form.StartPosition = FormStartPosition.CenterScreen;
        }
        internal static void Bounds(Control c, int x, int y, int w, int h)
        { c.SetBounds(Px(x), Px(y), Px(w), Px(h)); }
    }

    // The original 12E4 and the 12E4 Pro both report F13-F24. The low-level
    // keyboard hook cannot identify the sender of a shared key sequence.
    internal static class KeyboardModels
    {
        internal static volatile string Preferred = "";
        private static volatile int _models;
        private static int _last, _initialized;
        internal static string Buttons { get { return Select(_models, Preferred, false); } }
        internal static string Encoders { get { return Select(_models | (Pro22Input.Attached ? 4 : 0), Preferred, true); } }
        internal static bool Multiple { get { int m = _models; return (m & (m - 1)) != 0; } }
        internal static string GuideDevice(bool xbox)
        {
            int mask = _models | (Pro22Input.Attached ? 4 : 0);
            return mask == 0 && xbox ? "xbox" : Select(mask, Preferred, true);
        }
        internal static string Select(int mask, string preferred, bool encoder)
        {
            if (preferred == "keyboard" && (mask & 1) != 0) return "keyboard";
            if (preferred == "pro12" && (mask & 2) != 0) return "pro12";
            if (encoder && (mask & 4) != 0) return "pro22";
            return (mask & 2) != 0 ? "pro12" : "keyboard";
        }
        internal static int Model(string path)
        {
            if (path.IndexOf("VID_5754&PID_C401", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            if (path.IndexOf("VID_5754&PID_12E4", StringComparison.OrdinalIgnoreCase) >= 0) return 2;
            if (path.IndexOf("VID_5754&PID_22E4", StringComparison.OrdinalIgnoreCase) >= 0) return 4;
            return 0;
        }
        internal static void Refresh()
        {
            int now = Environment.TickCount;
            if (_initialized != 0 && unchecked((uint)(now - _last)) < 2000u) return;
            _last = now;
            try {
                int mask = 0;
                foreach (string path in RawKeyboardInput.DescribeRawKeyboards(true)) mask |= Model(path);
                if (mask != _models || _initialized == 0)
                    Logger.Info("Keyboard models: 22E4 Pro=" + ((mask & 4) != 0) + ", 12E4 Pro=" + ((mask & 2) != 0) + ", 12E4=" + ((mask & 1) != 0));
                _models = mask; _initialized = 1;
            } catch (Exception) { _initialized = 1; }
        }
    }
}
