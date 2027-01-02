using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    // Edits a private draft. Only Save/Import through the store can change the running bridge.
    // Focus restoration belongs to the bridge's owner via FormClosed, never to this form.
    internal sealed class WindowsProfileSettings : Form
    {
        private readonly WindowsProfileStore _store;
        private WindowsProfileDocument _draft;
        private string _device;
        private int _layer;
        private bool _loading;
        private readonly RadioButton[] _devices = new RadioButton[WindowsLayerProfiles.Devices.Length];
        private readonly ComboBox _layerPicker = Picker();
        private readonly TableLayoutPanel _mapping = new TableLayoutPanel();
        private readonly Dictionary<string, ComboBox> _bindings = new Dictionary<string, ComboBox>();
        private readonly CheckBox _enabled = new CheckBox { Text = "启用 Xbox 桌面控制", AutoSize = true };
        private readonly CheckBox _invert = new CheckBox { Text = "反转摇杆滚动方向", AutoSize = true };
        private readonly NumericUpDown _deadZone = Number(.05m, .4m, .01m, 2);
        private readonly NumericUpDown _speed = Number(200, 4000, 100, 0);
        private readonly NumericUpDown _scroll = Number(50, 2000, 50, 0);
        private readonly NumericUpDown _precision = Number(.1m, .7m, .05m, 2);
        private readonly TextBox _paused = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, AcceptsReturn = true };
        private readonly Label _status = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = Color.DimGray, Padding = new Padding(5) };
        private readonly Label _notice = new Label { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(4) };
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly TabPage _parameters = new TabPage("Xbox 参数与暂停应用");
        private readonly Button _botOrder;

        internal WindowsProfileSettings(WindowsProfileStore store, string initialDevice, int initialLayer, Action botOrder = null)
        {
            if (store == null) throw new ArgumentNullException("store");
            if (SessionSource.Orca && botOrder != null) _botOrder = Button("Orca Bot 排序…", botOrder);
            _store = store; _draft = store.Document;
            _device = Array.IndexOf(WindowsLayerProfiles.Devices, initialDevice) < 0 ? "keyboard" : initialDevice;
            _layer = initialLayer >= 0 && initialLayer <= 7 ? initialLayer : 0;
            Text = "CXT Bridge · 分层按键设置";
            BridgeUi.SizeWindow(this, 1180, 928, 914, 620);
            BackColor = Color.FromArgb(246, 248, 251);
            _tabs.Padding = new Point(BridgeUi.Px(13), BridgeUi.Px(6));
            _parameters.BackColor = Color.White;
            Disposed += delegate { if (!_parameters.IsDisposed) _parameters.Dispose(); };
            StartPosition = FormStartPosition.CenterScreen; ShowInTaskbar = true;
            BuildLayout(); PopulateParameters(); RenderMappings();
            _status.Text = store.LoadError ?? "各设备、各层独立保存。切换时保留草稿，点「保存并关闭」后生效。导入和导出包含全部设备。";
        }
        private void BuildLayout()
        {
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(BridgeUi.Px(14)), ColumnCount = 1, RowCount = 5 };
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, BridgeUi.Px(58)));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(shell);
            var header = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            for (int i = 0; i < _devices.Length; i++)
            {
                string id = WindowsLayerProfiles.Devices[i];
                var tab = new RadioButton { Text = WindowsLayerProfiles.DeviceNames[i], Appearance = Appearance.Button,
                    Size = new Size(BridgeUi.Px(128),BridgeUi.Px(40)), FlatStyle = FlatStyle.Flat,
                    TextAlign = ContentAlignment.MiddleCenter, Checked = _device == id, Tag = id };
                tab.FlatAppearance.BorderColor = Color.FromArgb(128,159,187);
                tab.FlatAppearance.CheckedBackColor = Color.FromArgb(20,86,145);
                tab.CheckedChanged += delegate {
                    tab.ForeColor = tab.Checked ? Color.White : Color.FromArgb(27,57,88);
                    if (tab.Checked && !_loading) ChangeSelection(id);
                };
                tab.ForeColor = tab.Checked ? Color.White : Color.FromArgb(27,57,88);
                header.Controls.Add(tab); _devices[i] = tab;
            }
            header.Controls.Add(new Label { Text = "  应用层", AutoSize = true, Padding = new Padding(0, BridgeUi.Px(9), 0, 0) });
            _layerPicker.Width = BridgeUi.Px(245);
            _layerPicker.Margin = new Padding(3,BridgeUi.Px(7),3,3);
            for (int i = 1; i <= 8; i++) _layerPicker.Items.Add(WindowsLayerProfiles.LayerName(i == 8 ? 0 : i));
            _layerPicker.SelectedIndex = (_layer == 0 ? 8 : _layer) - 1; header.Controls.Add(_layerPicker);
            shell.Controls.Add(header, 0, 0);
            var bindingsTab = new TabPage("本层按键") { BackColor = Color.White };
            _mapping.Dock = DockStyle.Top; _mapping.AutoSize = true; _mapping.ColumnCount = 4; _mapping.Padding = new Padding(6);
            _mapping.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BridgeUi.Px(138))); _mapping.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            _mapping.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BridgeUi.Px(138))); _mapping.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var scrollArea = new Panel { Dock = DockStyle.Fill, AutoScroll = true }; scrollArea.Controls.Add(_mapping); bindingsTab.Controls.Add(scrollArea);
            _tabs.TabPages.Add(bindingsTab); _tabs.TabPages.Add(_parameters); BuildParameters(); shell.Controls.Add(_tabs, 0, 1);
            shell.Controls.Add(_notice, 0, 2); shell.Controls.Add(_status, 0, 3);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 5, 0, 0) };
            footer.Controls.Add(Button("本层恢复默认", ResetLayer)); footer.Controls.Add(Button("导入配置…", Import)); footer.Controls.Add(Button("导出配置…", Export));
            if (_botOrder != null) footer.Controls.Add(_botOrder);
            var save = Button("保存并关闭", Save);
            save.FlatStyle = FlatStyle.Flat; save.BackColor = Color.FromArgb(20,86,145); save.ForeColor = Color.White;
            footer.Controls.Add(save);
            var close = Button("取消", delegate { Close(); }); close.DialogResult = DialogResult.Cancel; CancelButton = close; footer.Controls.Add(close);
            shell.Controls.Add(footer, 0, 4);
            _layerPicker.SelectedIndexChanged += delegate { ChangeSelection(_device); };
        }
        private void BuildParameters()
        {
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2, RowCount = 9 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, BridgeUi.Px(285))); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 7; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, BridgeUi.Px(42)));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(_enabled, 0, 0); table.SetColumnSpan(_enabled, 2);
            AddParameter(table, 1, "摇杆死区（0.05–0.40）", _deadZone);
            AddParameter(table, 2, "鼠标速度（像素 / 秒）", _speed);
            AddParameter(table, 3, "滚轮单位 / 秒（120 = 1 格）", _scroll);
            AddParameter(table, 4, "LT 精细移动倍率", _precision);
            table.Controls.Add(_invert, 0, 5); table.SetColumnSpan(_invert, 2);
            table.Controls.Add(new Label { Text = "前台处于以下进程时暂停手柄", AutoSize = true, Padding = new Padding(0, 8, 0, 0) }, 0, 6); table.SetColumnSpan(table.GetControlFromPosition(0, 6), 2);
            table.Controls.Add(_paused, 0, 7); table.SetColumnSpan(_paused, 2);
            var help = new Label { Text = "每行一个进程名，例如 steam.exe 或 MyGame。大小写不敏感，.exe 可省略；不是游戏窗口自动识别。\r\n暂停名单中的应用会忽略全部手柄操作。请离开该应用或从托盘菜单恢复；Xbox / View / Share 保留给系统。", AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
            table.Controls.Add(help, 0, 8); table.SetColumnSpan(help, 2); _parameters.Controls.Add(table);
        }
        private static void AddParameter(TableLayoutPanel table, int row, string title, Control control)
        {
            table.Controls.Add(new Label { Text = title, AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, row);
            table.Controls.Add(control, 1, row);
        }
        private void PopulateParameters()
        {
            _enabled.Checked = _draft.XboxEnabled; _deadZone.Value = (decimal)_draft.DeadZone;
            _speed.Value = (decimal)_draft.CursorSpeed; _scroll.Value = (decimal)_draft.ScrollSpeed; _precision.Value = (decimal)_draft.PrecisionScale;
            _invert.Checked = _draft.InvertScroll; _paused.Text = string.Join(Environment.NewLine, _draft.PausedProcesses.ToArray());
        }
        private void CaptureParameters()
        {
            _draft.XboxEnabled = _enabled.Checked; _draft.DeadZone = (double)_deadZone.Value; _draft.CursorSpeed = (double)_speed.Value;
            _draft.ScrollSpeed = (double)_scroll.Value; _draft.PrecisionScale = (double)_precision.Value; _draft.InvertScroll = _invert.Checked;
            var entries = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in _paused.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            { string entry = line.Trim(); if (entry.Length > 0 && seen.Add(entry)) entries.Add(entry); }
            _draft.PausedProcesses = entries;
        }
        private void CaptureMappings()
        {
            if (_loading) return;
            foreach (var item in _bindings)
            {
                var choice = item.Value.SelectedItem as ProfileChoice;
                if (choice != null && choice.Id != WindowsProfileStore.Resolve(_draft, _device, item.Key, _layer))
                    WindowsProfileStore.Put(_draft, _device, item.Key, _layer, choice.Id);
            }
        }
        internal void SelectDevice(string device)
        {
            int i = Array.IndexOf(WindowsLayerProfiles.Devices, device);
            if (i >= 0) _devices[i].Checked = true;
        }
        private void ChangeSelection(string device)
        {
            if (_loading) return;
            CaptureMappings(); _device = device;
            _layer = _layerPicker.SelectedIndex == 7 ? 0 : _layerPicker.SelectedIndex + 1;
            RenderMappings();
        }
        private void RenderMappings()
        {
            _loading = true; _mapping.SuspendLayout();
            try
            {
                if (_device == "xbox" && !_tabs.TabPages.Contains(_parameters)) _tabs.TabPages.Add(_parameters);
                if (_device != "xbox" && _tabs.TabPages.Contains(_parameters)) _tabs.TabPages.Remove(_parameters);
                _tabs.SelectedIndex = 0;
                if (_botOrder != null) _botOrder.Visible = _device == "pro12" || _device == "pro22";
                _bindings.Clear();
                _mapping.ColumnStyles[0].Width = _mapping.ColumnStyles[2].Width = BridgeUi.Px(_device == "xbox" ? 184 : 130);
                while (_mapping.Controls.Count > 0) { Control old = _mapping.Controls[0]; _mapping.Controls.Remove(old); old.Dispose(); }
                _mapping.RowStyles.Clear();
                List<ProfileControl> controls = WindowsLayerProfiles.Controls(_device); int half = (controls.Count + 1) / 2;
                _mapping.RowCount = half;
                for (int row = 0; row < half; row++) _mapping.RowStyles.Add(new RowStyle(SizeType.Absolute, BridgeUi.Px(41)));
                for (int i = 0; i < controls.Count; i++)
                {
                    ProfileControl item = controls[i]; int col = (i / half) * 2, row = i % half;
                    if (_device == "xbox")
                    {
                        if (i < 2) { col = i * 2; row = 0; }
                        else if (i < 14) { col = 0; row = i - 1; }
                        else { col = 2; row = i - 13; }
                    }
                    if (_device == "pro22")
                    {
                        // Left keys and K1-K3 on the left, numeric block and K4 on the right.
                        if (i < 7) { col = 0; row = i; }
                        else if (i < 19) { col = 2; row = i - 7; }
                        else if (i < 28) { col = 0; row = i - 12; }
                        else { col = 2; row = i - 16; }
                    }
                    _mapping.Controls.Add(new Label { Text = item.Title, AutoSize = true, ForeColor = Color.FromArgb(32,60,92),
                        Padding = new Padding(BridgeUi.Px(col == 2 ? 14 : 4), BridgeUi.Px(5), 0, 0) }, col, row);
                    var picker = Picker(); picker.Dock = DockStyle.Fill; picker.DropDownWidth = BridgeUi.Px(455);
                    picker.IntegralHeight = false; picker.DropDownHeight = BridgeUi.Px(420);
                    string current = WindowsProfileStore.Resolve(_draft, _device, item.Id, _layer);
                    foreach (ProfileChoice choice in WindowsLayerProfiles.Choices(_device, item.Id, _layer)) { picker.Items.Add(choice); if (choice.Id == current) picker.SelectedItem = choice; }
                    if (picker.SelectedIndex < 0) picker.SelectedIndex = picker.Items.Add(new ProfileChoice(current, "旧配置 · 当前模式停用"));
                    _bindings[item.Id] = picker; _mapping.Controls.Add(picker, col + 1, row);
                }
                _notice.Text = _device == "pro22"
                    ? "22E4 Pro · 可改 19 个短按键和 4 个旋钮。NUM、FN 组合、长按和硬件回车固定。\r\n" +
                        (SessionSource.Dual ? "FN + ＊ 切换已打开的 Orca 和 Codex。L1 数字打开 Orca 对话，L2 数字 1–9 打开 Codex 任务，0 新建聊天。左侧长按切 Bot。"
                        : SessionSource.Orca ? "FN + ＊ 切换 L1 对话和 L2 工作区。数字短按在 L1 按对话编号、L2 按标签位置打开。左侧长按切 Bot，FN + ／ 打开 Bot 08，FN + 0 新建对话。"
                        : "数字长按切到 Codex，左侧长按切到 tmux。")
                    : _device == "pro12"
                    ? (SessionSource.Dual ? "12E4 Pro · L1 左两列是 Bot，右两列是对话。L2 短按执行 Codex 操作。\r\n任意层长按 650 毫秒切回 Orca。键 12 可搭配其他键切换任务栏应用。"
                        : SessionSource.Orca
                        ? "12E4 Pro · 左两列是 Bot，右两列是对话。两边分别按行编号，上排 01、02，中排 03、04，下排 05、06。\r\nL1、L2 默认短按打开，任意层长按 650 毫秒切回 Orca。键 12 仍可搭配其他键切换任务栏应用。"
                        : "12E4 Pro · 本项目适配原厂 USB v3.0.3。用 CXT Hub 配置第 0 层和 7 号静态灯效 CXT Bridge。\r\n短按和旋钮可改，长按和 K12 组合固定。请勿刷普通版固件。")
                    : _device == "keyboard"
                    ? "12E4 · 普通版逐键状态灯需要本项目的 QMK 固件。这里的修改只保存到 Bridge。\r\n短按和旋钮可改，长按和 K12 组合固定。"
                    : "Xbox · 左列是基础动作，右列是 RT 组合。L3 打开设置，LT 精细移动，长按 Menu 暂停或恢复。\r\n" +
                        (SessionSource.Dual ? "短按 Menu 在 L2 打开 Codex 任务列表，在其他层打开 Orca 对话列表。"
                        : SessionSource.Orca ? "短按 Menu 打开 Orca 对话列表。Orca 层默认用 RT + L3 聚焦输入框。"
                        : "短按 Menu 选择任务或会话。终端层 RT + X 进入 copy-mode，RT + Y 暂存或恢复输入。");
            }
            finally { _mapping.ResumeLayout(); _loading = false; }
        }
        private void ResetLayer()
        {
            Dictionary<string, Dictionary<string, string>> layers;
            if (_draft.Bindings.TryGetValue(_device, out layers)) layers.Remove(_layer.ToString(CultureInfo.InvariantCulture));
            RenderMappings(); _status.Text = "已恢复当前设备、当前层的默认映射；点击“保存并关闭”生效。";
        }
        private void Save()
        {
            Try(delegate { CaptureMappings(); CaptureParameters(); _store.Replace(_draft); DialogResult = DialogResult.OK; Close(); });
        }
        private void Import()
        {
            using (var dialog = new OpenFileDialog { Title = "导入 Windows Bridge 配置", Filter = "Windows Bridge 配置 (*.json)|*.json", CheckFileExists = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) Try(delegate { WindowsProfileDocument next = WindowsProfileStore.Read(dialog.FileName); _draft = next; PopulateParameters(); RenderMappings(); _status.Text = "已读取配置草稿；点击“保存并关闭”后生效。"; });
        }
        private void Export()
        {
            using (var dialog = new SaveFileDialog { Title = "导出 Windows Bridge 配置", Filter = "Windows Bridge 配置 (*.json)|*.json", FileName = "cxt12e4-windows-profiles.json", DefaultExt = "json", AddExtension = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) Try(delegate {
                    if (string.Equals(Path.GetFullPath(dialog.FileName), _store.Path, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("请导出到其他位置；应用当前配置请使用保存按钮。");
                    CaptureMappings(); CaptureParameters(); WindowsProfileStore.WriteExport(dialog.FileName, _draft); _status.Text = "已导出配置草稿：" + dialog.FileName;
                });
        }
        private void Try(Action action)
        {
            try { action(); }
            catch (Exception e) { _status.Text = "未完成：" + e.Message; MessageBox.Show(this, e.Message, "配置未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        internal static ComboBox Picker()
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = BridgeUi.Px(28) };
            box.DrawItem += delegate(object sender, DrawItemEventArgs e) {
                e.DrawBackground();
                if (e.Index < 0 || e.Index >= box.Items.Count) return;
                Rectangle bounds = e.Bounds;
                bounds.Inflate(-BridgeUi.Px(5), 0);
                TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), e.Font, bounds, e.ForeColor,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
            return box;
        }
        private static NumericUpDown Number(decimal min, decimal max, decimal step, int decimals) { return new NumericUpDown { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = decimals, Width = BridgeUi.Px(180), ThousandsSeparator = true }; }
        internal static Button Button(string title, Action click)
        {
            var button = new Button { Text = title, AutoSize = true,
                MinimumSize = new Size(BridgeUi.Px(90), BridgeUi.Px(37)), Padding = new Padding(BridgeUi.Px(12), 0, BridgeUi.Px(12), 0) };
            button.Click += delegate { click(); }; return button;
        }
    }
}
