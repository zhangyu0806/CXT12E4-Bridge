using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Cxt1024Bridge
{
    // Only local preferences. Never include Bot IDs or names in portable layer profiles.
    internal sealed class OrcaBotOrder
    {
        internal const string Empty = "-"; // null means auto
        internal readonly string[] Pins;
        internal readonly Dictionary<string,string> Names;
        private readonly string[] _available, _previous;
        internal bool Reset { get; private set; }
        internal readonly bool Live;
        internal readonly bool LoadError;

        internal OrcaBotOrder(string[] pins, string[] previous, IEnumerable<string> available,
            IDictionary<string,string> names, bool live, bool loadError = false)
        {
            Pins = (string[])pins.Clone();
            _previous = previous;
            _available = available.ToArray();
            Names = new Dictionary<string,string>(names);
            Live = live;
            LoadError = loadError;
        }

        // Resolve fixed slots before filling remaining gaps. An unavailable, fixed
        // Bot still owns its key, even if there are >8 other bots to choose from.
        internal static string[] Resolve(string[] pins, string[] previous, IEnumerable<string> available)
        {
            var next = new string[OrcaSlots.BotCount];
            var free = new HashSet<string>(available);
            for (int i = 0; i < next.Length; i++)
                if (pins[i] != null && free.Remove(pins[i])) next[i] = pins[i];
            for (int i = 0; i < next.Length; i++)
                if (pins[i] == null && free.Remove(previous[i])) next[i] = previous[i];
            int slot = 0;
            foreach (var id in available)
            {
                if (!free.Remove(id)) continue;
                while (slot < next.Length && (pins[slot] != null || next[slot] != null)) slot++;
                if (slot == next.Length) break;
                next[slot++] = id;
            }
            return next;
        }

        internal string[] Preview() { return Resolve(Pins, _previous, _available); }
        internal void Select(int slot, string id)
        {
            if (id == Pins[slot]) return;
            if (id != null && id != Empty)
            {
                string[] current = Preview();
                int other = Array.IndexOf(Pins, id);
                if (other < 0) other = Array.IndexOf(current, id);
                if (other >= 0 && other != slot) Pins[other] = Pins[slot] ?? current[slot];
            }
            Pins[slot] = id;
        }

        internal void Automatic()
        {
            Array.Clear(Pins, 0, Pins.Length);
            Array.Clear(_previous, 0, _previous.Length);
            Reset = true;
        }

        private static string[] Validate(string[] values)
        {
            if (values == null || values.Length != OrcaSlots.BotCount)
                throw new InvalidDataException("Bot 排序需要 8 个位置。");
            var result = new string[values.Length];
            var used = new HashSet<string>();
            for (int i = 0; i < values.Length; i++)
            {
                string value = values[i];
                if (string.IsNullOrEmpty(value)) continue;
                if (value == Empty) { result[i] = Empty; continue; }
                Guid id;
                if (!Guid.TryParseExact(value, "D", out id) || id == Guid.Empty || !used.Add(id.ToString("D")))
                    throw new InvalidDataException("Bot 标识无效或重复，请重新选择。");
                result[i] = id.ToString("D");
            }
            return result;
        }

        internal static string[] Load(string path)
        {
            if (!File.Exists(path)) return new string[OrcaSlots.BotCount];
            if (new FileInfo(path).Length > 512) throw new InvalidDataException("Bot 排序文件过大。");
            return Validate(File.ReadAllLines(path));
        }

        internal static string[] Save(string path, string[] pins)
        {
            var values = Validate(pins);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, values);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return values;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
