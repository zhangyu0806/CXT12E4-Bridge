using System;
using System.Drawing;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    internal sealed class WindowsInputSettings : Form
    {
        private static readonly string[] Modes = { "保持当前状态", "中文", "英文（中文输入法）", "独立英文键盘" };
        private static readonly string[] Taps = { "交给系统", "中文", "英文（中文输入法）", "独立英文键盘", "切换中英文模式", "切换中英文键盘", "重置为窗口默认" };
        private readonly CheckBox _automatic = Check("进入窗口时自动切换输入法");
        private readonly CheckBox _tray = Check("在 Bridge 托盘悬停提示中显示中英文状态");
        private readonly CheckBox _pointer = Check("在鼠标旁持续显示状态，不替换系统指针");
        private readonly CheckBox _alt = Check("Alt 导航和鼠标");
        private readonly CheckBox _caps = Check("CapsLock 功能键");
        private readonly CheckBox _text = Check("时间、缩写与剪贴板");
        private readonly CheckBox _notion = Check("Notion 桌面版定位点击");
        private readonly ComboBox _left = Picker(Taps), _right = Picker(Taps), _fallback = Picker(Modes);
        private readonly ComboBox _reset = Picker(new[] { "保留大小写", "切换时关闭大写", "切换时开启大写" });
        private readonly NumericUpDown _duration = new NumericUpDown { Maximum = 10000, Increment = 100, Width = BridgeUi.Px(190) };
        private readonly ComboBox[] _layer = new ComboBox[8];
        private readonly DataGridView _rules = new DataGridView();
        private readonly Label _status = Note("", false);
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly Action<WindowsInputOptions> _save;

        internal WindowsInputSettings(WindowsInputOptions options, string process, Action<WindowsInputOptions> save)
        {
            _save = save;
            Text = "Windows 输入法与主键盘  ·  CXT Bridge";
            StartPosition = FormStartPosition.CenterScreen;
            BridgeUi.SizeWindow(this, 940, 730, 740, 520);
            _tabs.Padding = new Point(BridgeUi.Px(13), BridgeUi.Px(6));
            BackColor = Color.FromArgb(246, 248, 251);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(15,10,15,10) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);
            root.Controls.Add(Note("所有主键盘共用此设置。更换 CXT 型号或拔掉小键盘后仍然有效。", true));
            root.Controls.Add(_tabs);
            BuildGeneral(); BuildLayers(); BuildRules(process); BuildKeys();
            root.Controls.Add(_status);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = true };
            var apply = Button("保存并应用", delegate { TrySave(); });
            apply.BackColor = Color.FromArgb(28, 86, 160); apply.ForeColor = Color.White;
            apply.FlatStyle = FlatStyle.Flat;
            var cancel = Button("取消", delegate { Close(); });
            CancelButton = cancel;
            footer.Controls.Add(apply); footer.Controls.Add(cancel);
            footer.Controls.Add(Button("导入 KBL 配置…", delegate { Import(); }));
            footer.Controls.Add(Button("载入推荐预设", delegate {
                Populate(WindowsInputOptions.Preset());
                _status.Text = "已载入预设。检查各层默认值，再保存。请先退出独立的 KBL 和 HJKL。";
            }));
            footer.Controls.Add(Button("全部关闭", delegate {
                _automatic.Checked = _pointer.Checked = _tray.Checked = false;
                _left.SelectedIndex = _right.SelectedIndex = 0; _duration.Value = 0;
                _alt.Checked = _text.Checked = _caps.Checked = _notion.Checked = false;
                _status.Text = "保存后停用输入模块，窗口规则和设备设置保留。";
            }));
            root.Controls.Add(footer);
            Populate(options);
            _status.Text = options.Active ? "保存后立即生效。自动切层、设备映射与手柄配置独立保存。" :
                "功能尚未启用。可先载入推荐预设，再导入原 INI。请先退出独立的 KBL 和 HJKL。";
        }

        private static CheckBox Check(string text)
        { return new CheckBox { Text = text, AutoSize = true, Margin = new Padding(6,9,3,4) }; }
        private static ComboBox Picker(string[] items)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = BridgeUi.Px(270), Anchor = AnchorStyles.Left };
            c.Items.AddRange(items); c.SelectedIndex = 0; return c;
        }
        private static Button Button(string text, EventHandler handler)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(BridgeUi.Px(86), BridgeUi.Px(34)), Padding = new Padding(BridgeUi.Px(6),1,BridgeUi.Px(6),1) };
            b.Click += handler; return b;
        }
        private static Label Note(string text, bool strong)
        {
            var l = new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6,6,5,7),
                ForeColor = strong ? Color.FromArgb(24,52,93) : Color.FromArgb(64,83,106) };
            if (strong) l.Font = BridgeUi.TextFont(17, FontStyle.Bold);
            return l;
        }
        private TabPage Page(string title)
        {
            var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(14,11,14,11), AutoScroll = true };
            _tabs.TabPages.Add(page); return page;
        }
        private TableLayoutPanel Rows(string title)
        {
            var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BridgeUi.Px(266)));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            Page(title).Controls.Add(layout);
            return layout;
        }
        private static void Wide(TableLayoutPanel t, Control item)
        { t.Controls.Add(item); t.SetColumnSpan(item, 2); }
        private static void Row(TableLayoutPanel t, string label, Control item)
        { t.Controls.Add(Note(label, false)); t.Controls.Add(item); }

        private void BuildGeneral()
        {
            var t = Rows("输入法");
            Wide(t, _automatic);
            Row(t, "默认输入法", _fallback);
            Row(t, "单按左 Shift", _left);
            Row(t, "单按右 Shift", _right);
            Row(t, "大小写锁定", _reset);
            Wide(t, Note("使用单按 Shift 时，请关闭输入法自带的 Shift 切换。组合键不会触发单按。", false));
            Wide(t, Note("状态提示", true));
            Row(t, "提示时长（毫秒，0 为关闭）", _duration);
            Wide(t, _tray); Wide(t, _pointer);
            Wide(t, Note("中为中文，英为中文输入法的英文模式，EN 为独立英文键盘。缺少英文键盘时使用英。", false));
        }
        private void BuildLayers()
        {
            var t = Rows("应用层");
            Wide(t, Note("按前台应用所属的自动层选择输入法。临时手动切层不改变打字状态。", true));
            for (int i = 0; i < 8; i++)
            {
                int layer = BridgeDefinitions.ToInternalLayer(i + 1);
                _layer[i] = Picker(new[] { "使用默认输入法", Modes[0], Modes[1], Modes[2], Modes[3] });
                Row(t, WindowsLayerProfiles.LayerName(layer), _layer[i]);
            }
            Wide(t, Note("窗口规则优先于本页设置。进入窗口后手动改为其他输入法，会保留到下次进入。", false));
        }
        private void BuildRules(string process)
        {
            var page = Page("窗口规则");
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.Controls.Add(t);
            t.Controls.Add(Note("条件可写 Code.exe、ahk_class CabinetWClass 或窗口标题片段。首条模式生效，屏蔽优先。", false));
            _rules.Dock = DockStyle.Fill; _rules.AllowUserToAddRows = false;
            _rules.RowHeadersVisible = false; _rules.BackgroundColor = Color.White;
            _rules.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _rules.RowTemplate.Height = BridgeUi.Px(36); _rules.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _rules.ColumnHeadersHeight = BridgeUi.Px(40);
            _rules.MultiSelect = false; _rules.EditMode = DataGridViewEditMode.EditOnEnter;
            _rules.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "窗口条件", FillWeight = 160, SortMode = DataGridViewColumnSortMode.NotSortable });
            var mode = new DataGridViewComboBoxColumn { HeaderText = "操作", FlatStyle = FlatStyle.Flat, DataSource = InputRule.Labels };
            _rules.Columns.Add(mode); t.Controls.Add(_rules);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            buttons.Controls.Add(Button("添加规则", delegate { AddRule(""); }));
            var use = Button("添加当前应用", delegate { AddRule(process + ".exe"); });
            use.Enabled = !string.IsNullOrEmpty(process); buttons.Controls.Add(use);
            buttons.Controls.Add(Button("删除", delegate {
                if (_rules.CurrentRow != null) _rules.Rows.RemoveAt(_rules.CurrentRow.Index);
            }));
            buttons.Controls.Add(Button("上移", delegate { MoveRule(-1); }));
            buttons.Controls.Add(Button("下移", delegate { MoveRule(1); }));
            t.Controls.Add(buttons);
        }
        private void AddRule(string match)
        {
            int i = _rules.Rows.Add(match, InputRule.Labels[0]);
            _rules.CurrentCell = _rules.Rows[i].Cells[match.Length == 0 ? 0 : 1];
        }
        private void MoveRule(int offset)
        {
            _rules.EndEdit();
            var row = _rules.CurrentRow;
            if (row == null) return;
            int index = row.Index + offset;
            if (index < 0 || index >= _rules.RowCount) return;
            _rules.Rows.RemoveAt(row.Index); _rules.Rows.Insert(index, row);
            _rules.CurrentCell = row.Cells[0];
        }
        private void BuildKeys()
        {
            var t = Rows("主键盘快捷键");
            Wide(t, Note(WindowsInputOptions.MappingNote(), true));
            Wide(t, _alt);
            Wide(t, Note("H J K L 方向键    M / 翻页    逗号、句号 行首行尾    U I 退格删除    P 选到行尾    9 0 左右键", false));
            Wide(t, _caps);
            Wide(t, Note("按住 CapsLock 加 1 至 0、-、= 对应 F1 至 F12。Esc 为反引号，PgUp / PgDn 到行首行尾。", false));
            Wide(t, Note("单按 CapsLock 不切换大小写。Shift + CapsLock 切换大小写锁定。", false));
            Wide(t, _text);
            Wide(t, Note("英文模式下输入 sj 或 err 再按空格，分别插入时间或 E.R.。Ctrl + Shift + Win + L 插入时间。", false));
            Wide(t, Note("Ctrl + Alt + Shift + L 将剪贴板中的 Windows 路径转换为 WSL 路径。", false));
            Wide(t, _notion);
            Wide(t, Note("Ctrl + Alt + Shift + Win + P 点击后等待 300 毫秒，再向右 630、向下 410 像素点击。", false));
        }
        private void Populate(WindowsInputOptions o)
        {
            _automatic.Checked = o.AutoSwitch; _pointer.Checked = o.Pointer; _tray.Checked = o.Tray;
            _alt.Checked = o.AltKeys; _caps.Checked = o.CapsKeys; _text.Checked = o.TextKeys; _notion.Checked = o.Notion;
            _fallback.SelectedIndex = o.DefaultMode; _left.SelectedIndex = o.LeftShift; _right.SelectedIndex = o.RightShift;
            _reset.SelectedIndex = o.ResetCaps; _duration.Value = o.TipMilliseconds;
            for (int i = 0; i < 8; i++) _layer[i].SelectedIndex = o.Layers[i] + 1;
            _rules.Rows.Clear();
            foreach (var rule in o.Rules) _rules.Rows.Add(rule.Match, InputRule.Labels[rule.Action]);
        }
        internal WindowsInputOptions Draft()
        {
            _rules.EndEdit();
            var o = new WindowsInputOptions { AutoSwitch = _automatic.Checked, Pointer = _pointer.Checked, Tray = _tray.Checked,
                AltKeys = _alt.Checked, CapsKeys = _caps.Checked, TextKeys = _text.Checked, Notion = _notion.Checked,
                DefaultMode = _fallback.SelectedIndex, LeftShift = _left.SelectedIndex, RightShift = _right.SelectedIndex,
                ResetCaps = _reset.SelectedIndex, TipMilliseconds = (int)_duration.Value };
            for (int i = 0; i < 8; i++) o.Layers[i] = _layer[i].SelectedIndex - 1;
            foreach (DataGridViewRow row in _rules.Rows)
                o.Rules.Add(new InputRule { Match = Convert.ToString(row.Cells[0].Value).Trim(),
                    Action = Array.IndexOf(InputRule.Labels, Convert.ToString(row.Cells[1].Value)) });
            return o;
        }
        private void TrySave()
        {
            try { var draft = Draft(); draft.Validate(); _save(draft); Close(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private void Import()
        {
            using (var dialog = new OpenFileDialog { Filter = "KBLAutoSwitch 配置 (*.ini)|*.ini" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    int skipped;
                    var next = KblImport.Parse(KblImport.Read(dialog.FileName), Draft(), out skipped);
                    Populate(next); _tabs.SelectedIndex = 2;
                    _status.Text = "已读入 " + next.Rules.Count + " 条规则，跳过 " + skipped +
                        " 项快捷键或特殊规则。应用层改为跟随 INI，保留主键盘开关。保存后生效。";
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "未导入", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }
    }
}
