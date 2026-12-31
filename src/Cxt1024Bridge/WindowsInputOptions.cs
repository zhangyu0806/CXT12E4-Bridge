using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Cxt1024Bridge
{
    // Independent of the macro pad and Xbox profiles. Modes 1..3 follow KBL's INI.
    internal sealed class InputRule
    {
        public string Match { get; set; }
        public int Action { get; set; }
        internal const int NoHotkeys = 4, NoTip = 5, NoRetry = 6, NoCaps = 7;
        internal static readonly string[] Labels = { "不自动切换", "中文", "英文（中文输入法）", "英文键盘", "屏蔽快捷键", "隐藏提示", "跳过二次切换", "不重置大小写" };

        internal static bool Supported(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > 512 || pattern.IndexOfAny(new[] { '\0','\n','\r' }) >= 0) return false;
            string s = pattern.Trim().ToLowerInvariant();
            if (s == "ahk_exe" || s == "ahk_class" || s == "uwp") return false;
            foreach (string part in s.Split(' '))
                if (part.StartsWith("ahk_") && part != "ahk_exe" && part != "ahk_class") return false;
            return true;
        }

        internal bool Matches(ForegroundInfo app, string windowClass)
        {
            string s = Match.Trim();
            if (s.StartsWith("uwp ", StringComparison.OrdinalIgnoreCase)) s = s.Substring(4).Trim();
            if (s.IndexOf("ahk_", StringComparison.OrdinalIgnoreCase) < 0 && s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return string.Equals(s, app.ExecutableName, StringComparison.OrdinalIgnoreCase);
            // Accept combinations such as "New folder ahk_class TEdit ahk_exe TOTALCMD64.exe".
            for (;;)
            {
                int marker = s.LastIndexOf("ahk_", StringComparison.OrdinalIgnoreCase);
                if (marker < 0) break;
                int space = s.IndexOf(' ', marker);
                if (space < 0) return false;
                string value = s.Substring(space + 1).Trim();
                string kind = s.Substring(marker, space - marker).ToLowerInvariant();
                if (value == "" || (kind != "ahk_exe" && kind != "ahk_class") ||
                    !string.Equals(value, kind == "ahk_exe" ? app.ExecutableName : windowClass, StringComparison.OrdinalIgnoreCase))
                    return false;
                s = s.Substring(0, marker).Trim();
            }
            return s.Length == 0 || (app.Title ?? "").IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    internal sealed class InputPolicy
    {
        internal int Mode;
        internal bool NoHotkeys, NoTip, NoRetry, NoCaps;
    }

    internal sealed class WindowsInputOptions
    {
        public int Version { get; set; }
        public string Platform { get; set; }
        public bool AutoSwitch { get; set; }
        public int DefaultMode { get; set; }
        public int[] Layers { get; set; }
        public int LeftShift { get; set; }
        public int RightShift { get; set; }
        public int ResetCaps { get; set; }
        public int TipMilliseconds { get; set; }
        public bool Pointer { get; set; }
        public bool Tray { get; set; }
        public bool AltKeys { get; set; }
        public bool CapsKeys { get; set; }
        public bool TextKeys { get; set; }
        public bool Notion { get; set; }
        public List<InputRule> Rules { get; set; }

        public WindowsInputOptions()
        {
            Version = 1; Platform = "windows-input";
            Layers = new[] { -1,-1,-1,-1,-1,-1,-1,-1 };
            Rules = new List<InputRule>();
        }
        internal static WindowsInputOptions Preset()
        {
            return new WindowsInputOptions {
                AutoSwitch = true, LeftShift = 1, RightShift = 2, Tray = true, TipMilliseconds = 1200,
                AltKeys = true, CapsKeys = true, TextKeys = true, Notion = true,
                Layers = new[] { 1,2,1,1,2,2,1,0 },
                Rules = new List<InputRule> {
                    new InputRule { Match="Code.exe", Action=2 }, new InputRule { Match="cmd.exe", Action=2 },
                    new InputRule { Match="ahk_class CabinetWClass ahk_exe explorer.exe", Action=2 }
                }
            };
        }
        internal bool Active { get { return AutoSwitch || LeftShift != 0 || RightShift != 0 || Tray || Pointer ||
            TipMilliseconds > 0 || AltKeys || CapsKeys || TextKeys || Notion; } }

        internal void Validate()
        {
            if (Version != 1 || Platform != "windows-input" || Layers == null || Layers.Length != 8 ||
                Array.Exists(Layers, n => n < -1 || n > 3) || DefaultMode < 0 || DefaultMode > 3 ||
                LeftShift < 0 || LeftShift > 6 || RightShift < 0 || RightShift > 6 ||
                ResetCaps < 0 || ResetCaps > 2 || TipMilliseconds < 0 || TipMilliseconds > 10000 ||
                Rules == null || Rules.Count > 1024 ||
                Rules.Exists(r => r == null || r.Action < 0 || r.Action >= InputRule.Labels.Length || !InputRule.Supported(r.Match)))
                throw new ArgumentException("Windows 输入设置不正确。请检查窗口条件、模式和配置版本。");
        }

        internal InputPolicy Resolve(ForegroundInfo app, string windowClass)
        {
            var result = new InputPolicy();
            int mode = Layers[BridgeDefinitions.GetLayer(app.AutomaticLayer).Number - 1];
            result.Mode = mode < 0 ? DefaultMode : mode;
            bool matched = false;
            foreach (InputRule r in Rules)
            {
                if (!r.Matches(app, windowClass)) continue;
                switch (r.Action)
                {
                    case InputRule.NoHotkeys: result.NoHotkeys = true; break;
                    case InputRule.NoTip: result.NoTip = true; break;
                    case InputRule.NoRetry: result.NoRetry = true; break;
                    case InputRule.NoCaps: result.NoCaps = true; break;
                    case 0: result.Mode = 0; matched = true; break;
                    default: if (!matched) result.Mode = r.Action; matched = true; break;
                }
            }
            return result;
        }

        internal static WindowsInputOptions Load(string path)
        {
            if (!File.Exists(path)) return new WindowsInputOptions();
            if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("配置超过 1 MB。");
            string text = File.ReadAllText(path);
            var serializer = new JavaScriptSerializer();
            var root = serializer.DeserializeObject(text) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("Version") || !root.ContainsKey("Platform") || !root.ContainsKey("Rules") || !root.ContainsKey("Layers"))
                throw new InvalidDataException("缺少 Windows 输入配置标识。");
            var result = serializer.Deserialize<WindowsInputOptions>(text);
            result.Validate();
            return result;
        }
        internal void Save(string path)
        {
            Validate();
            string json = new JavaScriptSerializer().Serialize(this);
            if (Encoding.UTF8.GetByteCount(json) > 1024 * 1024) throw new InvalidDataException("配置超过 1 MB。");
            WindowsProfileStore.AtomicWrite(path, json, Path.ChangeExtension(path, "previous.json"));
        }

        internal static bool Swapped(byte[] map)
        {
            if (map == null || map.Length < 24) return false;
            uint count = BitConverter.ToUInt32(map, 8);
            if (count < 3 || count > (map.Length - 12) / 4) return false;
            bool caps = false, ctrl = false;
            for (int i = 0; i < count - 1; i++)
            {
                uint pair = BitConverter.ToUInt32(map, 12 + i * 4);
                caps |= pair == 0x003A001D; ctrl |= pair == 0x001D003A;
            }
            return caps && ctrl;
        }
        internal static string MappingNote()
        {
            try
            {
                object value = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Keyboard Layout", "Scancode Map", null);
                if (Swapped(value as byte[]))
                    return "系统已设置互换。实体 CapsLock 是左 Ctrl，实体左 Ctrl 是下面的 CapsLock 前缀。";
            }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            return "按 Windows 识别的逻辑键工作。Bridge 不交换左 Ctrl 和 CapsLock。";
        }
    }
}
