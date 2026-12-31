using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    internal sealed class WindowsBotSettings : Form
    {
        private readonly Func<OrcaBotOrder> _read;
        private readonly Action<OrcaBotOrder> _save;
        private readonly ComboBox[] _pickers = new ComboBox[OrcaSlots.BotCount];
        private readonly Label[] _preview = new Label[OrcaSlots.BotCount];
        private readonly Label _status = Caption("");
        private readonly ToolTip _tip = new ToolTip();
        private OrcaBotOrder _draft;
        private bool _loading;

        internal WindowsBotSettings(Func<OrcaBotOrder> read, Action<OrcaBotOrder> save)
        {
            _read = read; _save = save;
            Text = "CXT Bridge · Orca Bot 排序";
            BridgeUi.SizeWindow(this, 920, 648, 745, 475);
            BackColor = Color.FromArgb(246, 248, 251);
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(BridgeUi.Px(18)),
                ColumnCount = 1, RowCount = 4 };
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(shell);
            var intro = Caption("两台 Pro 共用同一顺序，12E4 Pro 使用前 6 位。选择已占用的 Bot 可交换位置。");
            intro.AutoSize = true; intro.Padding = new Padding(0,0,0,BridgeUi.Px(14));
            shell.Controls.Add(intro,0,0);
            var scroll = new Panel { AutoScroll = true, Dock = DockStyle.Fill, BackColor = Color.White };
            var table = new TableLayoutPanel { ColumnCount = 5, RowCount = 9, Dock = DockStyle.Top,
                AutoSize = true, Padding = new Padding(BridgeUi.Px(9)) };
            foreach (int width in new[] { 80,116,114 })
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BridgeUi.Px(width)));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            scroll.Controls.Add(table); shell.Controls.Add(scroll,0,1);
            var columns = new[] { "编号", "12E4 Pro", "22E4 Pro", "指定 Bot", "保存后显示" };
            for (int i = 0; i < columns.Length; i++)
            {
                var label = Caption(columns[i]);
                label.ForeColor = Color.FromArgb(20,86,145);
                table.Controls.Add(label,i,0);
            }
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, BridgeUi.Px(38)));
            var keys = new[] { "PRT", "SCR", "END", "PGD", "HOM", "PGU", "ALT", "FN + ／" };
            for (int i = 0; i < _pickers.Length; i++)
            {
                int slot = i;
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, BridgeUi.Px(48)));
                table.Controls.Add(Caption("Bot " + (i+1).ToString("00")),0,i+1);
                table.Controls.Add(Caption(i < 6 ? "键 " + (1 + 4*(i/2) + i%2) : "—"),1,i+1);
                table.Controls.Add(Caption(keys[i]),2,i+1);
                var picker = _pickers[i] = WindowsProfileSettings.Picker();
                picker.AccessibleName = "Bot " + (i+1).ToString("00");
                picker.DropDownWidth = BridgeUi.Px(450);
                picker.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                picker.SelectedIndexChanged += delegate {
                    if (_loading || picker.SelectedItem == null) return;
                    _draft.Select(slot, ((ProfileChoice)picker.SelectedItem).Id);
                    RefreshPreview();
                };
                table.Controls.Add(picker,3,i+1);
                var preview = _preview[i] = Caption("");
                preview.AutoEllipsis = true;
                table.Controls.Add(preview,4,i+1);
            }
            _status.AutoSize = true; _status.Padding = new Padding(0,BridgeUi.Px(10),0,BridgeUi.Px(8));
            shell.Controls.Add(_status,0,2);
            var footer = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var cancel = WindowsProfileSettings.Button("取消", Close);
            cancel.DialogResult = DialogResult.Cancel; CancelButton = cancel;
            var apply = WindowsProfileSettings.Button("保存并生效", Save);
            apply.FlatStyle = FlatStyle.Flat; apply.BackColor = Color.FromArgb(20,86,145); apply.ForeColor = Color.White;
            footer.Controls.Add(cancel); footer.Controls.Add(apply);
            footer.Controls.Add(WindowsProfileSettings.Button("全部自动", delegate { _draft.Automatic(); RefreshPreview(); }));
            footer.Controls.Add(WindowsProfileSettings.Button("刷新列表", Reload));
            shell.Controls.Add(footer,0,3);
            Disposed += delegate { _tip.Dispose(); };
            Reload();
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(34,54,76), UseMnemonic = false };
        }

        private void Reload()
        {
            var next = _read();
            if (_draft != null)
            {
                if (_draft.Reset) next.Automatic();
                _draft.Pins.CopyTo(next.Pins,0);
            }
            _draft = next;
            foreach (var id in next.Pins)
                if (id != null && id != OrcaBotOrder.Empty && !next.Names.ContainsKey(id))
                    next.Names[id] = "未找到 · " + id.Substring(0,8);
            var names = next.Names.OrderBy(pair => pair.Value).ThenBy(pair => pair.Key).ToArray();
            foreach (var group in names.GroupBy(pair => pair.Value).Where(g => g.Count() > 1))
                foreach (var pair in group) next.Names[pair.Key] = pair.Value + " · " + pair.Key.Substring(0,8);
            _loading = true;
            foreach (var picker in _pickers)
            {
                picker.BeginUpdate();
                picker.Items.Clear();
                picker.Items.Add(new ProfileChoice(null, "自动补位"));
                picker.Items.Add(new ProfileChoice(OrcaBotOrder.Empty, "留空"));
                foreach (var pair in names) picker.Items.Add(new ProfileChoice(pair.Key, next.Names[pair.Key]));
                picker.EndUpdate();
            }
            _status.Text = next.LoadError ? "旧排序文件无法读取。请重新选择或点「全部自动」，保存后覆盖旧文件。"
                : !next.Live ? "暂未连上 Orca。可打开 Orca 后刷新列表，已指定的位置仍会保留。"
                : next.Names.Count == 0 ? "未找到本机 Bot。请在 Orca 添加 Bot 后刷新列表。"
                : "留空或主对话不可用时亮白灯。排序仅保存在本机，保存后立即生效，普通对话不受影响。";
            RefreshPreview();
        }

        private void RefreshPreview()
        {
            _loading = true;
            var ids = _draft.Preview();
            for (int i = 0; i < ids.Length; i++)
            {
                var picker = _pickers[i];
                picker.SelectedItem = picker.Items.Cast<ProfileChoice>().First(x => x.Id == _draft.Pins[i]);
                var label = _preview[i];
                bool unavailable = _draft.Pins[i] != null && _draft.Pins[i] != OrcaBotOrder.Empty && (ids[i] == null || !_draft.Live);
                label.Text = unavailable ? "不可用 · 已保留" : _draft.Pins[i] == OrcaBotOrder.Empty ? "留空" :
                    !_draft.Live || ids[i] == null ? "待补位" : _draft.Names[ids[i]];
                label.ForeColor = unavailable ? Color.DarkGoldenrod : ids[i] == null ? Color.DimGray : Color.FromArgb(20,86,145);
                _tip.SetToolTip(picker, picker.Text);
            }
            _loading = false;
        }

        private void Save()
        {
            try { _save(_draft); }
            catch (Exception ex) { _status.Text = "未能保存，原顺序仍有效。请检查设置文件权限。" + ex.Message; return; }
            DialogResult = DialogResult.OK; Close();
        }
    }
}
