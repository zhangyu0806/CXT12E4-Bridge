using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    internal sealed class WindowsChooserRecord
    {
        internal string Kind, Id, Title, CompletionRevision;
        internal int TabIndex;
        internal AiTaskState State;
        public override string ToString() { return Title; }
    }

    // Freeze identities when opening the panel; do not resolve a changed slot
    // number when the user confirms a row later.
    internal sealed class WindowsControllerChooser : Form
    {
        private readonly List<WindowsChooserRecord>[] _records;
        private readonly ComboBox _group = new ComboBox();
        private readonly ListBox _rows = new ListBox();
        private readonly Label _empty = new Label();
        private bool _selected;
        private readonly int _activeTab;
        internal event Action<WindowsChooserRecord> Selected;

        internal WindowsControllerChooser(List<WindowsChooserRecord> tasks,
            List<WindowsChooserRecord> terminals, int layer, int activeTab = -1, bool codexOnly = false)
        {
            _activeTab = activeTab;
            _records = codexOnly ? new[] { tasks } : SessionSource.Orca ? new[] { terminals } : new[] { tasks, terminals };
            Text = "Bridge · 任务与会话";
            BridgeUi.SizeWindow(this, 700, 525, 580, 380);
            TopMost = true; KeyPreview = true;
            _group.DropDownStyle = ComboBoxStyle.DropDownList;
            if (codexOnly)
            {
                Text = "Bridge · Codex 任务列表";
                _group.Items.Add("Codex · 与数字键对应的任务编号");
                _group.Enabled = false;
            }
            else if (activeTab >= 0)
            {
                Text = "Bridge · Orca 工作区";
                _group.Items.Add("当前标签栏  ·  从左到右");
                _group.Enabled = false;
            }
            else if (SessionSource.Orca)
            {
                Text = "Bridge · Orca 对话";
                _group.Items.Add(KeyboardModels.GuideDevice(false) == "pro12"
                    ? "12E4 Pro · 左两列 Bot 01–06  ·  右两列对话 01–06"
                    : "22E4 Pro · 左侧 Bot 01–08  ·  数字对话 01–10  ·  FN + ／ 打开 Bot 08");
                _group.Enabled = false;
            }
            else _group.Items.AddRange(new object[] { "Codex 任务", "tmux 已有会话" });
            BridgeUi.Bounds(_group, 18, 18, 664, 36); _group.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _group.SelectedIndexChanged += delegate { Reload(); };
            Controls.Add(_group);
            BridgeUi.Bounds(_rows, 18, 64, 664, 410); _rows.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _rows.DrawMode = DrawMode.OwnerDrawFixed; _rows.ItemHeight = BridgeUi.Px(48);
            _rows.DrawItem += DrawRow; _rows.DoubleClick += delegate { Confirm(); };
            Controls.Add(_rows);
            _empty.Text = SessionSource.Orca ? "暂无可选项目，请打开对应应用" : "暂无可选项目；这里不会新建 tmux 会话";
            _empty.AutoSize = false; _empty.TextAlign = ContentAlignment.MiddleCenter;
            BridgeUi.Bounds(_empty, 22, 170, 656, 64); _empty.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            Controls.Add(_empty); _empty.BringToFront();
            var hint = new Label { Text = "↑ ↓ 选择    A / Enter 确认    B / Esc 返回    LB / RB 切组", AutoSize = false };
            BridgeUi.Bounds(hint, 18, 479, 664, 32); hint.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(hint);
            if (SessionSource.Orca) hint.Text = "↑ ↓ 选择    A / Enter 打开对话    B / Esc 返回";
            if (codexOnly) hint.Text = "↑ ↓ 选择    A / Enter 打开任务    B / Esc 返回";
            if (activeTab >= 0) hint.Text = "转动 K1 或按 ↑ ↓ 选择    按下 K1 或 Enter 打开    Esc 取消";
            _group.SelectedIndex = !SessionSource.Orca && layer == 2 ? 1 : 0;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                string control = e.KeyCode == Keys.Enter ? "a" : e.KeyCode == Keys.Escape ? "b" :
                    e.KeyCode == Keys.Up ? "up" : e.KeyCode == Keys.Down ? "down" :
                    e.KeyCode == Keys.Left ? "lb" : e.KeyCode == Keys.Right ? "rb" : null;
                if (control != null) { HandleButton(control, true); e.Handled = true; e.SuppressKeyPress = true; }
            };
        }

        internal bool HandleButton(string button, bool down)
        {
            if (IsDisposed || !Visible) return false;
            if (!down || _selected) return true;
            switch (button)
            {
                case "a": Confirm(); break;
                case "b": case "menu": Close(); break;
                case "lb": case "left": _group.SelectedIndex = 0; break;
                case "rb": case "right": if (_records.Length > 1) _group.SelectedIndex = 1; break;
                case "up": MoveSelection(-1); break;
                case "down": MoveSelection(1); break;
            }
            return true;
        }
        private void Reload()
        {
            _rows.Items.Clear();
            foreach (WindowsChooserRecord record in _records[Math.Max(0, _group.SelectedIndex)]) _rows.Items.Add(record);
            _empty.Visible = _rows.Items.Count == 0;
            if (_rows.Items.Count > 0) _rows.SelectedIndex = _activeTab >= 0 ? _activeTab : 0;
        }
        private void MoveSelection(int delta)
        {
            int count = _rows.Items.Count; if (count == 0) return;
            _rows.SelectedIndex = _activeTab >= 0 ? OrcaDesktop.OffsetTab(count, _rows.SelectedIndex, delta) :
                (Math.Max(0, _rows.SelectedIndex) + delta + count) % count;
        }
        private void Confirm()
        {
            var record = _rows.SelectedItem as WindowsChooserRecord;
            if (_selected || record == null) return;
            _selected = true;
            var handler = Selected; if (handler != null) handler(record);
        }
        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground(); if (e.Index < 0) return;
            var record = (WindowsChooserRecord)_rows.Items[e.Index];
            if (_activeTab >= 0)
            {
                TextRenderer.DrawText(e.Graphics, record.Title + (e.Index == _activeTab ? "    · 当前" : ""),
                    Font, Rectangle.Inflate(e.Bounds, -BridgeUi.Px(12), 0), e.ForeColor,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
                e.DrawFocusRectangle();
                return;
            }
            Color color = record.State == AiTaskState.Thinking ? Color.RoyalBlue :
                record.State == AiTaskState.Completed ? Color.ForestGreen :
                record.State == AiTaskState.WaitingForInput ? Color.DarkOrange :
                record.State == AiTaskState.Error ? Color.Firebrick : Color.Gray;
            using (var brush = new SolidBrush(color)) e.Graphics.FillRectangle(brush, e.Bounds.X + BridgeUi.Px(12), e.Bounds.Y + BridgeUi.Px(16), BridgeUi.Px(14), BridgeUi.Px(14));
            bool isTask = record.Kind == "task";
            string state = record.State == AiTaskState.Thinking ? "运行中" : record.State == AiTaskState.Completed ? (isTask ? "完成未查看" : "新完成") :
                record.State == AiTaskState.WaitingForInput ? "等待输入" : record.State == AiTaskState.Error ? "出错" : (isTask ? "空闲 / 已查看 / 已停止" : "空闲 / 已查看");
            TextRenderer.DrawText(e.Graphics, record.Title + "  ·  " + state, Font,
                new Rectangle(e.Bounds.X + BridgeUi.Px(38), e.Bounds.Y + BridgeUi.Px(12), e.Bounds.Width - BridgeUi.Px(46), BridgeUi.Px(30)), e.ForeColor,
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            e.DrawFocusRectangle();
        }
    }
}
