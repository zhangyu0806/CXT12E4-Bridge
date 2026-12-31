using System;
using System.Drawing;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    // Click-through indicator. Never changes the system cursor theme.
    internal sealed class InputBadge : Form
    {
        private readonly Label _label;
        internal InputBadge()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = true; Opacity = 0.95;
            _label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                Font = BridgeUi.TextFont(16, FontStyle.Bold), ForeColor = Color.White };
            Controls.Add(_label);
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x80000 | 0x80 | 0x20;
                return p;
            }
        }
        internal void Display(string text, bool chinese)
        {
            if (_label.Text != text)
            {
                _label.Text = text;
                BackColor = chinese ? Color.FromArgb(0, 107, 93) : Color.FromArgb(38, 68, 138);
                Size measured = TextRenderer.MeasureText(text, _label.Font);
                ClientSize = new Size(Math.Max(30, measured.Width + 12), measured.Height + 8);
            }
            Point point = Cursor.Position;
            Rectangle area = Screen.FromPoint(point).WorkingArea;
            int x = point.X + 20, y = point.Y + 22;
            if (x + Width > area.Right) x = point.X - Width - 12;
            if (y + Height > area.Bottom) y = point.Y - Height - 10;
            Location = new Point(Math.Max(area.Left,x), Math.Max(area.Top,y));
            if (!Visible) Show();
        }
    }
}
