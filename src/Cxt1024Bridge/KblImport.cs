using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Cxt1024Bridge
{
    // Read data only. No includes, launch commands, updater settings or AHK execution.
    internal static class KblImport
    {
        private static readonly Dictionary<string,int> Sections = new Dictionary<string,int> {
            { "中文窗口", 1 }, { "英文窗口", 2 }, { "英文输入法窗口", 3 }, { "切换屏蔽窗口列表", 0 },
            { "热键屏蔽窗口列表", InputRule.NoHotkeys }, { "切换提示屏蔽窗口列表", InputRule.NoTip },
            { "二次切换屏蔽窗口列表", InputRule.NoRetry }
        };

        internal static string Read(string path)
        {
            if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("INI 超过 1 MB。");
            try { return File.ReadAllText(path, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { return File.ReadAllText(path, Encoding.GetEncoding(936)); }
        }
        internal static WindowsInputOptions Parse(string ini, WindowsInputOptions previous, out int skipped)
        {
            var next = new WindowsInputOptions {
                AltKeys = previous.AltKeys, CapsKeys = previous.CapsKeys, TextKeys = previous.TextKeys,
                Notion = previous.Notion, AutoSwitch = true, DefaultMode = 1, LeftShift = 1, RightShift = 2,
                ResetCaps = 1, Tray = true, Pointer = true
            };
            var groups = new List<InputRule>();
            var groupMembers = new Dictionary<string,string>();
            string section = "", capsExceptions = "";
            bool tips = true, recognized = false;
            int duration = 1500;
            skipped = 0;
            foreach (string raw in ini.TrimStart('\uFEFF').Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }
                int separator = line.IndexOf('=');
                if (separator < 0) continue;
                string key = line.Substring(0, separator).Trim(), value = line.Substring(separator + 1).Trim();
                if (value == "") continue;
                int mode, n;
                if (Sections.TryGetValue(section, out mode))
                {
                    if (!InputRule.Supported(value)) { skipped++; continue; }
                    next.Rules.Add(new InputRule { Match = value, Action = mode });
                    recognized = true;
                }
                else if (section == "自定义窗口组")
                {
                    string[] parts = value.Split('=');
                    if (parts.Length < 3 || !int.TryParse(parts[1], out mode) || mode < 0 || mode > 3) { skipped++; continue; }
                    groupMembers[parts[0]] = parts[2];
                    if (mode != 0) groups.Add(new InputRule { Match = parts[2], Action = mode });
                }
                else if (section == "基本设置" && int.TryParse(value, out n))
                {
                    switch (key)
                    {
                        case "自动切换": next.AutoSwitch = n == 1; recognized = true; break;
                        case "默认输入法": next.DefaultMode = n; recognized = true; break;
                        case "切换提示": tips = n != 0; break;
                        case "切换提示时间": duration = Math.Min(10000, Math.Max(0, n)); break;
                        case "鼠标指针显示输入法": next.Pointer = n == 1; break;
                        case "托盘图标显示输入法": next.Tray = n == 1; break;
                    }
                }
                else if (section == "特殊热键" && int.TryParse(value, out n))
                {
                    if (key == "左Shift") { next.LeftShift = n; recognized = true; }
                    else if (key == "右Shift") { next.RightShift = n; recognized = true; }
                    else if (n != 0) skipped++;
                }
                else if (section == "高级设置" && key == "切换重置大小写")
                {
                    string[] parts = value.Split(new[] { '|' }, 2);
                    if (int.TryParse(parts[0], out n)) next.ResetCaps = n;
                    if (parts.Length > 1) capsExceptions = parts[1];
                }
                else if (section == "热键设置" || section == "自定义操作") skipped++;
            }
            if (capsExceptions.Length != 0)
                groups.Add(new InputRule { Match = capsExceptions, Action = InputRule.NoCaps });
            foreach (InputRule group in groups)
                foreach (string part in group.Match.Split('|'))
                {
                    string members;
                    if (!groupMembers.TryGetValue(part, out members)) members = part;
                    foreach (string item in members.Split('|'))
                    {
                        if (!InputRule.Supported(item) || item == "AllGlobalWin" || groupMembers.ContainsKey(item))
                        { skipped++; continue; }
                        next.Rules.Add(new InputRule { Match = item.Trim(), Action = group.Action });
                    }
                }
            if (!recognized) throw new ArgumentException("未识别到 KBL 的输入法设置或窗口规则，请检查文件。");
            next.TipMilliseconds = tips ? duration : 0;
            next.Validate();
            return next;
        }
    }
}
