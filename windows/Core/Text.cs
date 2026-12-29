using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HacKey.Core
{
    /// <summary>Forgiving name matching, so "dwnl" finds "Downloads" and "sysset" finds "System Settings".</summary>
    public static class Fuzzy
    {
        /// <summary>Lower is better; null means no match. Exact, prefix, word start, substring, initials, close letters.</summary>
        public static int? Rank(string title, string needle)
        {
            title = (title ?? "").ToLowerInvariant();
            needle = (needle ?? "").ToLowerInvariant();
            if (needle.Length == 0) return 0;
            if (title == needle) return 0;
            if (title.StartsWith(needle, StringComparison.Ordinal)) return 1;
            var words = Words(title);
            if (words.Any(w => w.StartsWith(needle, StringComparison.Ordinal))) return 2;
            if (title.IndexOf(needle, StringComparison.Ordinal) >= 0) return 3;
            if (needle.Length < 2) return null;
            if (new string(words.Select(w => w[0]).ToArray()).StartsWith(needle, StringComparison.Ordinal)) return 4;
            // Letters in order, but close together: "dwnl" is a typo, letters spread over a long title are a coincidence.
            int matched = 0, first = -1;
            for (int offset = 0; offset < title.Length; offset++)
            {
                if (title[offset] != needle[matched]) continue;
                if (first < 0) first = offset;
                if (++matched == needle.Length) return offset - first < needle.Length * 2 ? 5 : (int?)null;
            }
            return null;
        }

        private static List<string> Words(string text)
        {
            var words = new List<string>();
            var current = new StringBuilder();
            foreach (var c in text)
            {
                if (char.IsLetterOrDigit(c)) current.Append(c);
                else if (current.Length > 0) { words.Add(current.ToString()); current.Length = 0; }
            }
            if (current.Length > 0) words.Add(current.ToString());
            return words;
        }
    }

    public static class Labels
    {
        private const string Alphabet = "asdfjklghqwertyuiopzxcvbnm";

        /// <summary>Fixed-width labels, so no label is a prefix of another.</summary>
        public static string[] Letters(int count)
        {
            if (count <= 0) return new string[0];
            int size = Alphabet.Length, width = 1, capacity = size;
            while (capacity < count) { width++; capacity *= size; }
            var labels = new string[count];
            for (int value = 0; value < count; value++)
            {
                var chars = new char[width];
                int remaining = value;
                for (int position = width - 1; position >= 0; position--)
                {
                    chars[position] = Alphabet[remaining % size];
                    remaining /= size;
                }
                labels[value] = new string(chars);
            }
            return labels;
        }

        /// <summary>Single digits for scroll areas; at most ten are addressable.</summary>
        public static string[] Digits(int count)
        {
            return Enumerable.Range(0, Math.Min(Math.Max(count, 0), 10)).Select(i => i.ToString()).ToArray();
        }
    }

    /// <summary>Release versions such as "v0.4.0" or "win-v0.10.1", compared number by number.</summary>
    public static class Versions
    {
        public static bool IsNewer(string candidate, string current)
        {
            var next = Parts(candidate);
            var old = Parts(current);
            for (int i = 0; i < Math.Max(next.Length, old.Length); i++)
            {
                int a = i < next.Length ? next[i] : 0, b = i < old.Length ? old[i] : 0;
                if (a != b) return a > b;
            }
            return false;
        }

        private static int[] Parts(string text)
        {
            return (text ?? "").TrimStart('w', 'i', 'n', '-', 'v').Split('.').Select(part =>
            {
                int number;
                return int.TryParse(new string(part.TakeWhile(char.IsDigit).ToArray()), out number) ? number : 0;
            }).ToArray();
        }
    }

    /// <summary>Recognises a modifier pressed and released on its own: no other key, modifier or click in between.</summary>
    public sealed class ModifierTap
    {
        public const double MaxSeconds = 0.4;
        private readonly Mods _key;
        private double? _since;
        private Mods _held;

        public ModifierTap(Mods key = Mods.Alt) { _key = key; }

        /// <summary>Call on every modifier change. True when a clean tap just ended.</summary>
        public bool Change(Mods modifiers, double time)
        {
            var before = _held;
            // A held key repeats its own key-down: nothing changed.
            if (modifiers == before) return false;
            _held = modifiers;
            if (before == Mods.None && modifiers == _key) { _since = time; return false; }
            var start = _since;
            _since = null;
            return modifiers == Mods.None && before == _key && start != null && time - start.Value <= MaxSeconds;
        }

        /// <summary>A key, click or scroll happened: whatever is held is part of a combination.</summary>
        public void Interrupt() { _since = null; }
    }
}
namespace HacKey.Core
{
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>The Windows releases are tagged win-v*, apart from the Mac ones, so neither updater sees the other.</summary>
    public static class Releases
    {
        public sealed class Release
        {
            public string Tag, ZipName, ZipUrl, SumsUrl;
        }

        public const string SumsName = "SHA256SUMS-windows.txt";

        /// <summary>The newest Windows release above the current version, or null.</summary>
        public static Release Pick(string feedJson, string current)
        {
            var list = Json.Parse(feedJson) as List<object>;
            Release best = null;
            foreach (var entry in (list ?? new List<object>()).OfType<Dictionary<string, object>>())
            {
                var tag = Text(entry, "tag_name");
                if (!tag.StartsWith("win-v") || Flag(entry, "draft") || Flag(entry, "prerelease")) continue;
                if (!Versions.IsNewer(tag, best == null ? current : best.Tag)) continue;
                var release = new Release { Tag = tag };
                object assets;
                if (entry.TryGetValue("assets", out assets) && assets is List<object>)
                    foreach (var asset in ((List<object>)assets).OfType<Dictionary<string, object>>())
                    {
                        var name = Text(asset, "name");
                        if (name.StartsWith("HacKey-Windows-") && name.EndsWith(".zip")) { release.ZipName = name; release.ZipUrl = Text(asset, "browser_download_url"); }
                        if (name == SumsName) release.SumsUrl = Text(asset, "browser_download_url");
                    }
                best = release;
            }
            return best;
        }

        public static bool ChecksumListed(string sums, string digest, string fileName)
        {
            return sums.Split('\n').Select(l => l.Trim().Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries))
                .Any(p => p.Length == 2 && p[0].ToLowerInvariant() == digest.ToLowerInvariant() && p[1].TrimStart('*') == fileName);
        }

        private static string Text(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) && value is string ? (string)value : "";
        }

        private static bool Flag(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) && value is bool && (bool)value;
        }
    }
}
