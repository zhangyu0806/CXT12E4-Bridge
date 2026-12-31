// Compile with the same source list and references as build.ps1, using
// /main:Cxt1024Bridge.WindowsSettingsSmoke. No visible top-level windows.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    internal static class WindowsSettingsSmoke
    {
        private static T Field<T>(Form f, string field)
        {
            return (T)f.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f);
        }
        private static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
        }
        private sealed class HiddenHost : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
        }
        private static void Show(Control host, Form f)
        {
            f.TopLevel = false; host.Controls.Add(f); f.Show(); Application.DoEvents();
            Console.WriteLine("{0}: {1} x {2}, font {3}px", f.GetType().Name, f.Width, f.Height, f.Font.Size);
        }
        private static void Render(Form f, string name)
        {
            if (Environment.GetEnvironmentVariable("CXT_RENDER_SETTINGS") != "1") return;
            using (var b = new Bitmap(f.Width, f.Height)) {
                f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size));
                using (var small = new Bitmap(b, b.Width * 16 / (int)f.Font.Size, b.Height * 16 / (int)f.Font.Size))
                    small.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        private static Button FindButton(Control parent, string title)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Button && c.Text == title) return (Button)c;
                Button child = FindButton(c, title); if (child != null) return child;
            }
            return null;
        }
        [STAThread]
        private static void Main()
        {
            BridgeUi.Initialize(); Application.EnableVisualStyles(); SessionSource.ForTest(true);
            string testDir = Path.Combine(Path.GetTempPath(), "CxtTest-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(testDir, "profiles.windows.json");
            string[] ids = { "button.1", "button.1", "button.1", "a" };
            string[] expected = { "key.tab", "edit.copy", "key.end", "key.escape" };
            int[] counts = {31,24,24,26};
            try
            {
                using (var host = new HiddenHost { ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-12000,-12000), Size = Screen.PrimaryScreen.Bounds.Size })
                {
                    host.Show(); Application.DoEvents();
                    int orderOpened = 0;
                    using (var f = new WindowsProfileSettings(new WindowsProfileStore(path), "pro22", 1, delegate { orderOpened++; }))
                    {
                        Show(host, f);
                        for (int i=0; i<4; i++)
                        {
                            string name = WindowsLayerProfiles.Devices[i];
                            f.SelectDevice(name); Application.DoEvents();
                            var map = Field<Dictionary<string,ComboBox>>(f,"_bindings");
                            var tabs = Field<TabControl>(f, "_tabs");
                            var order = FindButton(f,"Orca Bot 排序…");
                            Check(order.Visible == (i < 2), "ordering only on Pro pages");
                            if (order.Visible) order.PerformClick();
                            Check(map.Count == counts[i] && tabs.TabCount == (i == 3 ? 2 : 1), "wrong page " + name);
                            foreach (ComboBox box in map.Values) {
                                Check(box.SelectedItem != null && box.Text.Length > 0 && box.Height <= BridgeUi.Px(41), "invalid row " + name);
                                Check(TextRenderer.MeasureText(box.Text,box.Font).Width + BridgeUi.Px(24) < box.Width, "clipped " + box.Text);
                                Check(box.Right <= box.Parent.Width, "clipped column " + name);
                            }
                            Render(f,"ui-" + name);
                            var picker = map[ids[i]];
                            foreach (ProfileChoice choice in picker.Items) if (choice.Id == expected[i]) { picker.SelectedItem = choice; break; }
                            Check(((ProfileChoice)picker.SelectedItem).Id == expected[i], "missing choice");
                        }
                        Field<TabControl>(f,"_tabs").SelectedIndex = 1; Application.DoEvents(); Render(f,"ui-parameters");
                        f.SelectDevice("pro22"); Application.DoEvents();
                        Check(!File.Exists(path), "draft was committed");
                        FindButton(f,"保存并关闭").PerformClick();
                    }
                    Check(orderOpened == 2, "both order shortcuts");
                    var disk = new WindowsProfileStore(path);
                    for (int i=0; i<4; i++) Check(disk.Action(WindowsLayerProfiles.Devices[i],ids[i],1) == expected[i], "save " + i);
                    using (var f = new WindowsProfileSettings(disk, "pro12", 1))
                    {
                        Show(host, f);
                        FindButton(f,"本层恢复默认").PerformClick();
                        FindButton(f,"保存并关闭").PerformClick();
                    }
                    disk = new WindowsProfileStore(path);
                    expected[1] = "button.1";
                    for (int i=0; i<4; i++) Check(disk.Action(WindowsLayerProfiles.Devices[i],ids[i],1) == expected[i], "isolated reset " + i);
                    string a = Guid.NewGuid().ToString(), b = Guid.NewGuid().ToString(), c = Guid.NewGuid().ToString();
                    var names = new Dictionary<string,string> { {a,"文档助手"}, {b,"测试助手"}, {c,"值班助手"} };
                    string orderPath = Path.Combine(testDir,"order.txt");
                    Func<OrcaBotOrder> read = () => new OrcaBotOrder(OrcaBotOrder.Load(orderPath),new string[8],new[]{a,b},names,true);
                    Action<OrcaBotOrder> save = d => OrcaBotOrder.Save(orderPath, d.Pins);
                    using (var f = new WindowsBotSettings(read,save))
                    {
                        Show(host,f);
                        var boxes = Field<ComboBox[]>(f,"_pickers");
                        var labels = Field<Label[]>(f,"_preview");
                        Check(boxes.Length == 8 && labels[0].Text == names[a] && labels[1].Text == names[b], "auto preview");
                        foreach (ProfileChoice choice in boxes[0].Items)
                            if (choice.Id == b) { boxes[0].SelectedItem = choice; break; }
                        Check(labels[0].Text == names[b] && labels[1].Text == names[a], "visible swap");
                        foreach (ProfileChoice choice in boxes[2].Items)
                            if (choice.Id == c) { boxes[2].SelectedItem = choice; break; }
                        boxes[7].SelectedIndex = 1;
                        FindButton(f,"刷新列表").PerformClick();
                        Check(!File.Exists(orderPath) && labels[2].Text.Contains("保留") && labels[7].Text=="留空","retain draft");
                        Render(f,"bots");
                        FindButton(f,"保存并生效").PerformClick();
                    }
                    var saved = OrcaBotOrder.Load(orderPath);
                    Check(saved[0] == b && saved[1] == a && saved[2] == c && saved[7] == OrcaBotOrder.Empty, "saved order");
                    using (var f = new WindowsBotSettings(read,save))
                    {
                        Show(host,f);
                        Check(Field<Label[]>(f,"_preview")[0].Text == names[b],"reload");
                        FindButton(f,"全部自动").PerformClick();
                        Check(Field<Label[]>(f,"_preview")[0].Text == names[a], "reset");
                        FindButton(f,"取消").PerformClick();
                    }
                    Check(OrcaBotOrder.Load(orderPath)[0] == b && !File.ReadAllText(path).Contains(b),"cancel and local only");
                    Console.WriteLine("PASS Orca bot order shortcuts, swap, reserved key, refresh, save, reload and cancel");
                    using (var f = new WindowsInputSettings(WindowsInputOptions.Preset(), "", delegate {}))
                    {
                        Show(host, f);
                        var tabs = Field<TabControl>(f,"_tabs");
                        Check(tabs.TabCount == 4, "input pages");
                        for (int i=0; i<tabs.TabCount; i++) { tabs.SelectedIndex=i; Application.DoEvents(); Render(f,"ui-keys-" + i); }
                    }
                    using (var f = new WindowsControllerChooser(new List<WindowsChooserRecord>(),
                        new List<WindowsChooserRecord> { new WindowsChooserRecord { Title="01 · 示例对话", Kind="orca" } },1))
                    {
                        Show(host, f); Render(f, "ui-chooser");
                    }
                }
                Console.WriteLine("PASS four device pages, draft, save, reopen, isolated reset, IME and chooser");
            }
            finally { if (Directory.Exists(testDir)) Directory.Delete(testDir,true); }
        }
    }
}
