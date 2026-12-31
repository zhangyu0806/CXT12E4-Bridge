using System;
using System.Drawing;
using System.IO;
using System.Text;

namespace Cxt1024Bridge
{
    // Test logical keys only. No hook, real typing, clipboard, registry, IME or HID writes.
    internal static class WindowsInputTests
    {
        private static int _checks;
        private static void Check(bool ok, string name)
        {
            _checks++;
            if (!ok) throw new InvalidOperationException("Windows input: " + name);
        }

        private sealed class Sequence
        {
            internal readonly WindowsInputOptions Options = WindowsInputOptions.Preset();
            internal readonly PersonalKeys Keys = new PersonalKeys();
            internal object Window = new object();
            internal IntPtr Focus = (IntPtr)25;
            internal int Tick;
            internal bool Latin = true, Notion;
            internal int Edge(int key, bool down, int modifiers = 0)
            { return Keys.Translate(Window, Options, key, down, modifiers, Notion, Latin, ++Tick, Focus); }
            internal int Tap(int key, int mods = 0)
            {
                int action = Edge(key, true, mods);
                Check(Edge(key, false, mods) == (action == 0 ? 0 : PersonalKeys.Drop), "paired up " + key);
                return action;
            }
        }
        internal static void Run()
        {
            _checks = 0;
            var seq = new Sequence();
            Check(!new WindowsInputOptions().Active, "opt-in by default");
            Check(WindowsInputOptions.Swapped(new byte[] { 0,0,0,0,0,0,0,0,3,0,0,0,29,0,58,0,58,0,29,0,0,0,0,0 }),
                "logical CapsLock comes from the physical left Ctrl after Windows remap");
            Check(!WindowsInputOptions.Swapped(null) && !WindowsInputOptions.Swapped(new byte[24]), "no guessed swap");
            int[] keys = { Vk.H,Vk.J,Vk.K,Vk.L,Vk.M,Vk.OemSlash,Vk.U,Vk.OemComma,Vk.OemPeriod,Vk.I,Vk.P,Vk.Nine,Vk.Zero };
            int[] actions = { Vk.Left,Vk.Down,Vk.Up,Vk.Right,Vk.PageUp,Vk.PageDown,Vk.Back,Vk.Home,Vk.End,Vk.Delete,
                PersonalKeys.SelectEnd,PersonalKeys.Click,PersonalKeys.RightClick };
            for (int i = 0; i < keys.Length; i++)
            {
                Check(seq.Tap(keys[i], PersonalKeys.Alt) == actions[i], "Alt action " + i);
                Check(seq.Tap(keys[i], PersonalKeys.Ctrl) == 0, "Ctrl passes through " + i);
            }
            Check(seq.Edge(PersonalKeys.Caps,true) == PersonalKeys.Drop, "Caps prefix");
            int[] row = { Vk.One,Vk.Two,Vk.Three,Vk.Four,Vk.Five,Vk.Six,Vk.Seven,Vk.Eight,Vk.Nine,Vk.Zero,Vk.OemMinus,Vk.OemPlus };
            for (int i = 0; i < row.Length; i++) Check(seq.Tap(row[i]) == Vk.F1 + i, "function " + (i+1));
            Check(seq.Tap(Vk.Escape) == 0xC0 && seq.Tap(Vk.PageUp) == Vk.Home && seq.Tap(Vk.PageDown) == Vk.End, "Caps editing");
            Check(seq.Edge(PersonalKeys.Caps,false) == PersonalKeys.Drop && seq.Tap(Vk.One) == 0, "Caps released");
            Check(seq.Edge(Vk.LeftShift,true) == 0 && seq.Tap(PersonalKeys.Caps,1) == PersonalKeys.ToggleCaps &&
                seq.Edge(Vk.LeftShift,false) == 0, "Shift Caps does not switch IME");
            Check(seq.Edge(Vk.LeftShift,true) == 0 && seq.Edge(Vk.LeftShift,false) == PersonalKeys.ShiftAction + 1, "left tap");
            Check(seq.Edge(Vk.RightShift,true) == 0 && seq.Edge(Vk.RightShift,false) == PersonalKeys.ShiftAction + 2, "right tap");
            seq.Edge(Vk.LeftShift,true); seq.Tap(Vk.A,1);
            Check(seq.Edge(Vk.LeftShift,false) == 0, "Shift chord");
            seq.Edge(Vk.LeftShift,true); seq.Tick += 705;
            Check(seq.Edge(Vk.LeftShift,false) == 0, "long Shift");
            seq.Edge(Vk.RightShift,true); seq.Keys.BreakSequence();
            Check(seq.Edge(Vk.RightShift,false) == 0, "private edge cancels Shift");
            for (int vk = 0x7c; vk <= 0x87; vk++)
                Check(seq.Tap(vk,2) == 0, "F13-F24 never remapped " + vk);
            Check(seq.Tap(Vk.RightControl) == 0 && seq.Tap(Vk.LeftControl) == 0, "neither Ctrl is owned");
            Check(seq.Edge(Vk.H,true,4) == Vk.Left && seq.Edge(Vk.H,true,4) == Vk.Left, "Alt repeat");
            seq.Window = new object();
            Check(seq.Edge(Vk.H,true,4) == PersonalKeys.Drop && seq.Edge(Vk.H,false) == PersonalKeys.Drop, "repeat quarantined through focus change");
            Check(seq.Tap(Vk.L,7) == PersonalKeys.Wsl && seq.Tap(Vk.L,11) == PersonalKeys.Time, "actual L bindings");
            Check(seq.Tap(Vk.P,15) == 0, "four modifiers outside Notion");
            seq.Notion = true; Check(seq.Tap(Vk.P,15) == PersonalKeys.NotionClick, "Notion scoped");
            Check(!WindowsInputService.CanClick(new Rectangle(0,0,640,480),new Point(12,10),new Point(642,420)), "cancel outside window");
            seq.Tap(Vk.S); seq.Tap(Vk.J);
            Check(seq.Tap(Vk.Space) == PersonalKeys.ExpandTime, "sj");
            seq.Tap(Vk.E); seq.Tap(Vk.R); seq.Tap(Vk.R);
            Check(seq.Tap(Vk.Space) == PersonalKeys.ExpandErr, "err");
            seq.Tap(Vk.A); seq.Tap(Vk.S); seq.Tap(Vk.J);
            Check(seq.Tap(Vk.Space) == 0, "no mid-word expansion");
            seq.Tap(Vk.S); seq.Tap(Vk.J); seq.Focus = (IntPtr)26;
            Check(seq.Tap(Vk.Space) == 0, "different edit control");
            seq.Tap(Vk.S); seq.Tap(Vk.J); seq.Keys.ObservePointer(new Point(12, 20), 0);
            Check(seq.Tap(Vk.Space) == 0, "pointer moved within same control");
            seq.Tap(Vk.S); seq.Tap(Vk.J); seq.Keys.ObservePointer(new Point(12, 20), 1);
            Check(seq.Tap(Vk.Space) == 0, "mouse press cancels replacement");
            seq.Edge(Vk.LeftShift,true); seq.Keys.ObservePointer(new Point(12, 20), 2);
            Check(seq.Edge(Vk.LeftShift,false) == 0, "Shift mouse selection");
            seq.Tap(Vk.S); seq.Tap(Vk.J);
            Check(seq.Edge(Vk.Space,true) == PersonalKeys.ExpandTime, "possible expansion");
            seq.Keys.PassThrough(Vk.Space);
            Check(seq.Edge(Vk.Space,false) == 0, "cancelled expansion keeps original keyup");
            seq.Latin = false; seq.Tap(Vk.S); seq.Tap(Vk.J);
            Check(seq.Tap(Vk.Space) == 0, "IME composition left alone");
            seq.Options.AltKeys = seq.Options.CapsKeys = seq.Options.Notion = seq.Options.TextKeys = false;
            Check(seq.Tap(PersonalKeys.Caps) == 0 && seq.Tap(Vk.H,4) == 0 && seq.Tap(Vk.L,7) == 0 && seq.Tap(Vk.P,15) == 0, "independent switches");
            var time = new DateTime(2024,2,29,7,8,59);
            Check(PersonalKeys.Timestamp(time) == "2024-02-29 07:08", "invariant timestamp");
            Check(PersonalKeys.WslPath(@"D:\中文 目录\foo") == "/mnt/d/中文 目录/foo" &&
                PersonalKeys.WslPath("") == "" && PersonalKeys.WslPath(@"\\host\dir") == "//host/dir", "path");
            var batch = InputSender.PersonalBatch(PersonalKeys.ExpandTime,Vk.Enter,0,time);
            Check(batch.Length == 36 && batch[0].Union.Keyboard.VirtualKeyCode == Vk.Back &&
                batch[35].Union.Keyboard.ScanCode == '8', "sj does not submit");
            batch = InputSender.PersonalBatch(Vk.Left,Vk.H,Vk.LeftAlt,time);
            Check(batch.Length == 8 && batch[2].Union.Keyboard.Flags == 2 &&
                batch[3].Union.Keyboard.VirtualKeyCode == Vk.Left && batch[5].Union.Keyboard.VirtualKeyCode == Vk.LeftAlt, "atomic Alt restore");

            var preset = WindowsInputOptions.Preset();
            var f = new ForegroundInfo { AutomaticLayer = 0, Title = "Example", ExecutableName = "Code.exe" };
            Check(preset.Resolve(f,"").Mode == 2, "Code on L8");
            f.ExecutableName = "chrome.exe";
            Check(preset.Resolve(f,"").Mode == 0, "different app on same layer");
            f.AutomaticLayer = 1;
            Check(preset.Resolve(f,"").Mode == 1, "L1");
            f.AutomaticLayer = 2;
            Check(preset.Resolve(f,"").Mode == 2, "L2");
            Check(WindowsIme.ActionMode(4,1,0) == 2 && WindowsIme.ActionMode(5,1,0) == 3 &&
                WindowsIme.ActionMode(6,1,2) == 2 && WindowsIme.ActionMode(4,0,2) == 0, "toggles and reset");
            int mode = 3;
            IntPtr cn = (IntPtr)0x08040804, en = (IntPtr)0x04090409;
            Check(WindowsIme.Choose(cn,new[] {cn},ref mode) == cn && mode == 2, "Chinese layout only");
            mode = 3;
            Check(WindowsIme.Choose(cn,new[] {cn,en},ref mode) == en && mode == 3, "English available");

            const string ini = "[基本设置]\r\n自动切换=1\r\n默认输入法=2\r\n[特殊热键]\n左Shift=4\n右Shift=0\n" +
                "[英文窗口]\neditor=ahk_exe Code.exe\n[中文窗口]\nfoo=Example ahk_class Edit ahk_exe chrome.exe\n" +
                "[热键屏蔽窗口列表]\nx=chrome.exe\n[自定义窗口组]\n1=终端=3=wt.exe|WindowsTerminal.exe=备注\n[自定义操作]\n1=1=k-~Enter=6=reset\n";
            int skipped;
            var imported = KblImport.Parse(ini,preset,out skipped);
            Check(imported.LeftShift == 4 && imported.RightShift == 0 && imported.AltKeys && skipped == 1, "INI separate from HJKL");
            Check(imported.Resolve(f,"Edit").Mode == 1 && imported.Resolve(f,"Other").Mode == 2 && imported.Resolve(f,"Edit").NoHotkeys, "combined window criteria");
            imported.Rules.Add(new InputRule { Match = "Chrome.exe", Action = 0 });
            Check(imported.Resolve(f,"Edit").Mode == 0, "exclusion overrides");
            f.ExecutableName = "wt.exe";
            Check(imported.Resolve(f,"").Mode == 3, "group");
            bool reject = false;
            try { KblImport.Parse("[unrelated]\r\nk=v", preset, out skipped); } catch (ArgumentException) { reject = true; }
            Check(reject,"unrecognized file");
            string dir = Path.Combine(Path.GetTempPath(), "CxtInput-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "input.windows.json"), source = Path.Combine(dir, "test.ini");
            try
            {
                foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.GetEncoding(936) })
                {
                    File.WriteAllText(source, ini, encoding);
                    Check(KblImport.Read(source) == ini, "INI encoding " + encoding.CodePage);
                }
                preset.Save(path); imported.Save(path);
                Check(WindowsInputOptions.Load(path).Resolve(f,"").Mode == 3 && WindowsInputOptions.Load(Path.ChangeExtension(path,"previous.json")).DefaultMode == 0,
                    "input roundtrip and backup");
                File.WriteAllText(path, "{\"Platform\":\"macos\"}");
                reject = false;
                try { WindowsInputOptions.Load(path); } catch (InvalidDataException) { reject = true; }
                Check(reject, "reject foreign profiles");
            }
            finally
            {
                File.Delete(path); File.Delete(Path.ChangeExtension(path,"previous.json")); File.Delete(source); Directory.Delete(dir);
            }
            Console.WriteLine("PASS " + _checks + " Windows IME and personal keyboard checks (isolated)");
        }
    }
}
