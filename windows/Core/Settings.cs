using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HacKey.Core
{
    /// <summary>Letter keys that scroll or act as arrows. Order: up, left, down, right.</summary>
    public enum KeySet { Vim, Ijkl, Wasd }
    public enum ArrowHold { Alt, Ctrl, Win }
    public enum ScrollHold { CtrlAlt, AltShift, AltWin, CtrlWin, Custom }
    public enum AppearanceMode { System, Light, Dark }
    public enum LabelSize { Small, Medium, Large }

    public static class SettingNames
    {
        public static string[] Letters(this KeySet keys)
        {
            switch (keys)
            {
                case KeySet.Vim: return new[] { "k", "h", "j", "l" };
                case KeySet.Ijkl: return new[] { "i", "j", "k", "l" };
                default: return new[] { "w", "a", "s", "d" };
            }
        }

        public static string Title(this KeySet keys)
        {
            return keys == KeySet.Vim ? "H J K L (Vim)" : keys == KeySet.Ijkl ? "I J K L (arrow layout)" : "W A S D";
        }

        public static Mods Modifier(this ArrowHold hold)
        {
            return hold == ArrowHold.Alt ? Mods.Alt : hold == ArrowHold.Ctrl ? Mods.Ctrl : Mods.Win;
        }

        public static Mods Modifiers(this ScrollHold hold)
        {
            switch (hold)
            {
                case ScrollHold.CtrlAlt: return Mods.Ctrl | Mods.Alt;
                case ScrollHold.AltShift: return Mods.Alt | Mods.Shift;
                case ScrollHold.AltWin: return Mods.Alt | Mods.Win;
                case ScrollHold.CtrlWin: return Mods.Ctrl | Mods.Win;
                default: return Mods.None;
            }
        }

        public static string Title(this ScrollHold hold)
        {
            return hold == ScrollHold.Custom ? "Custom" : KeyCombo.NameOf(hold.Modifiers());
        }

        public static float FontSize(this LabelSize size)
        {
            return size == LabelSize.Small ? 11 : size == LabelSize.Medium ? 14 : 18;
        }
    }

    public sealed class Settings
    {
        public KeyCombo ClickPrimary = new KeyCombo(Vk.K, Mods.Ctrl | Mods.Shift);
        public KeyCombo ClickSecondary = new KeyCombo(Vk.K, Mods.Ctrl | Mods.Alt);
        public KeyCombo Scroll = new KeyCombo(Vk.J, Mods.Ctrl | Mods.Shift);
        public bool LabelsOnlyMode;
        public bool ContinuousMode;
        public bool ReturnToClick = true;
        public bool ScrollModeEnabled;
        public bool OptionTapClick;
        /// <summary>Wheel units per press; 120 is one notch of a mouse wheel.</summary>
        public int ScrollSpeed = 120;
        public KeySet ScrollKeys = KeySet.Vim;
        public bool ArrowLayerEnabled;
        public ArrowHold ArrowHold = ArrowHold.Alt;
        public KeySet ArrowKeys = KeySet.Ijkl;
        public bool TypingScrollEnabled;
        public ScrollHold TypingScrollHold = ScrollHold.Custom;
        public KeySet TypingScrollKeys = KeySet.Ijkl;
        public KeyCombo TypingScrollUp = new KeyCombo(Vk.Semicolon, Mods.Alt);
        public KeyCombo TypingScrollDown = new KeyCombo(Vk.Quote, Mods.Alt);
        public AppearanceMode Appearance = AppearanceMode.System;
        public LabelSize LabelSize = LabelSize.Medium;
        public bool CapsLockAsOption;
        /// <summary>Caps Lock switches the letter arrow keys on and off instead of capitals.</summary>
        public bool CapsLockTogglesArrows;
        public bool RunAsAdmin;
        public bool WelcomeShown;
        public int MaxTargets = 160;
        /// <summary>Program names without ".exe", lower case.</summary>
        public SortedSet<string> IgnoredApps = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        public Settings Clone() { return FromJson(ToJson()); }

        public string ToJson()
        {
            return Json.Write(new Dictionary<string, object>
            {
                { "clickActivationPrimary", Store(ClickPrimary) },
                { "clickActivationSecondary", Store(ClickSecondary) },
                { "scrollActivation", Store(Scroll) },
                { "labelsOnlyMode", LabelsOnlyMode },
                { "continuousMode", ContinuousMode },
                { "returnToClick", ReturnToClick },
                { "scrollModeEnabled", ScrollModeEnabled },
                { "optionTapClick", OptionTapClick },
                { "scrollSpeed", ScrollSpeed },
                { "scrollKeys", Name(ScrollKeys) },
                { "arrowLayerEnabled", ArrowLayerEnabled },
                { "arrowHold", Name(ArrowHold) },
                { "arrowKeys", Name(ArrowKeys) },
                { "typingScrollEnabled", TypingScrollEnabled },
                { "typingScrollHold", Name(TypingScrollHold) },
                { "typingScrollKeys", Name(TypingScrollKeys) },
                { "typingScrollUp", Store(TypingScrollUp) },
                { "typingScrollDown", Store(TypingScrollDown) },
                { "appearance", Name(Appearance) },
                { "labelSize", Name(LabelSize) },
                { "capsLockAsOption", CapsLockAsOption },
                { "capsLockTogglesArrows", CapsLockTogglesArrows },
                { "runAsAdmin", RunAsAdmin },
                { "welcomeShown", WelcomeShown },
                { "maxTargets", MaxTargets },
                { "ignoredApps", IgnoredApps.ToArray() },
            });
        }

        /// <summary>Throws on broken JSON. A missing or mistyped field keeps its default.</summary>
        public static Settings FromJson(string text)
        {
            var map = Json.Parse(text) as Dictionary<string, object>;
            if (map == null) throw new FormatException("not an object");
            var s = new Settings();
            var defaults = new Settings();
            s.ClickPrimary = Combo(map, "clickActivationPrimary", s.ClickPrimary);
            s.ClickSecondary = Combo(map, "clickActivationSecondary", s.ClickSecondary);
            s.Scroll = Combo(map, "scrollActivation", s.Scroll);
            // A hand-edited file with clashing shortcuts would make one mode unreachable.
            if (s.Scroll.Conflicts(s.ClickPrimary) || s.Scroll.Conflicts(s.ClickSecondary))
            {
                s.ClickPrimary = defaults.ClickPrimary;
                s.ClickSecondary = defaults.ClickSecondary;
                s.Scroll = defaults.Scroll;
            }
            s.LabelsOnlyMode = Flag(map, "labelsOnlyMode", s.LabelsOnlyMode);
            s.ContinuousMode = Flag(map, "continuousMode", s.ContinuousMode);
            s.ReturnToClick = Flag(map, "returnToClick", s.ReturnToClick);
            s.ScrollModeEnabled = Flag(map, "scrollModeEnabled", s.ScrollModeEnabled);
            s.OptionTapClick = Flag(map, "optionTapClick", s.OptionTapClick);
            s.ScrollKeys = Choice(map, "scrollKeys", s.ScrollKeys);
            s.ArrowLayerEnabled = Flag(map, "arrowLayerEnabled", s.ArrowLayerEnabled);
            s.ArrowHold = Choice(map, "arrowHold", s.ArrowHold);
            s.ArrowKeys = Choice(map, "arrowKeys", s.ArrowKeys);
            s.TypingScrollEnabled = Flag(map, "typingScrollEnabled", s.TypingScrollEnabled);
            s.TypingScrollHold = Choice(map, "typingScrollHold", s.TypingScrollHold);
            s.TypingScrollKeys = Choice(map, "typingScrollKeys", s.TypingScrollKeys);
            s.TypingScrollUp = Combo(map, "typingScrollUp", s.TypingScrollUp);
            s.TypingScrollDown = Combo(map, "typingScrollDown", s.TypingScrollDown);
            s.Appearance = Choice(map, "appearance", s.Appearance);
            s.LabelSize = Choice(map, "labelSize", s.LabelSize);
            s.CapsLockAsOption = Flag(map, "capsLockAsOption", s.CapsLockAsOption);
            // Caps Lock has one job: a hand-edited file cannot give it two.
            s.CapsLockTogglesArrows = Flag(map, "capsLockTogglesArrows", s.CapsLockTogglesArrows) && !s.CapsLockAsOption;
            s.RunAsAdmin = Flag(map, "runAsAdmin", s.RunAsAdmin);
            s.WelcomeShown = Flag(map, "welcomeShown", s.WelcomeShown);
            s.ScrollSpeed = Number(map, "scrollSpeed", s.ScrollSpeed, 1, 1200);
            s.MaxTargets = Number(map, "maxTargets", s.MaxTargets, 1, 676);
            object apps;
            if (map.TryGetValue("ignoredApps", out apps) && apps is List<object>)
                foreach (var app in ((List<object>)apps).OfType<string>()) s.IgnoredApps.Add(app.ToLowerInvariant());
            return s;
        }

        private static string Name(Enum value)
        {
            var name = value.ToString();
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        private static bool Flag(Dictionary<string, object> map, string key, bool fallback)
        {
            object value;
            return map.TryGetValue(key, out value) && value is bool ? (bool)value : fallback;
        }

        private static int Number(Dictionary<string, object> map, string key, int fallback, int min, int max)
        {
            object value;
            if (!map.TryGetValue(key, out value) || !(value is double)) return fallback;
            return (int)Math.Max(min, Math.Min(max, (double)value));
        }

        private static T Choice<T>(Dictionary<string, object> map, string key, T fallback) where T : struct
        {
            object value;
            if (map.TryGetValue(key, out value) && value is string)
                foreach (T candidate in Enum.GetValues(typeof(T)))
                    if (Name((Enum)(object)candidate) == (string)value) return candidate;
            return fallback;
        }

        private static readonly string[] ModNames = { "ctrl", "shift", "alt", "win" };

        private static object Store(KeyCombo combo)
        {
            var map = new Dictionary<string, object>
            {
                { "keyCode", combo.Code },
                { "modifiers", ModNames.Where((n, i) => ((int)combo.Modifiers & (1 << i)) != 0).ToArray() },
            };
            if (combo.Extra.Length > 0) map["extraKeyCodes"] = combo.Extra;
            return map;
        }

        private static KeyCombo Combo(Dictionary<string, object> map, string key, KeyCombo fallback)
        {
            object value;
            var stored = map.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
            if (stored == null) return fallback;
            object code, modifiers, extra;
            if (!stored.TryGetValue("keyCode", out code) || !(code is double)) return fallback;
            var mods = Mods.None;
            if (stored.TryGetValue("modifiers", out modifiers) && modifiers is List<object>)
                foreach (var name in ((List<object>)modifiers).OfType<string>())
                {
                    int i = Array.IndexOf(ModNames, name);
                    if (i >= 0) mods |= (Mods)(1 << i);
                }
            var extras = stored.TryGetValue("extraKeyCodes", out extra) && extra is List<object>
                ? ((List<object>)extra).OfType<double>().Select(d => (int)d).ToArray() : new int[0];
            var combo = new KeyCombo((int)(double)code, mods, extras);
            return combo.IsSafeGlobalShortcut ? combo : fallback;
        }

        /// <summary>Scroll step when the press belongs to scroll-while-typing: {dx, dy}, else null.</summary>
        public int[] TypingScroll(KeyPress press)
        {
            if (!TypingScrollEnabled) return null;
            if (TypingScrollHold == ScrollHold.Custom)
            {
                if (TypingScrollUp.Matches(press)) return new[] { 0, ScrollSpeed };
                if (TypingScrollDown.Matches(press)) return new[] { 0, -ScrollSpeed };
                return null;
            }
            var wanted = TypingScrollHold.Modifiers();
            // Shift means "faster", unless it is one of the two keys held.
            bool shiftIsSpare = (wanted & Mods.Shift) == 0;
            var held = shiftIsSpare ? press.Modifiers & ~Mods.Shift : press.Modifiers;
            int direction = Array.IndexOf(TypingScrollKeys.Letters(), press.Key);
            if (held != wanted || direction < 0) return null;
            int step = shiftIsSpare && (press.Modifiers & Mods.Shift) != 0 ? ScrollSpeed * 10 : ScrollSpeed;
            var steps = new[] { new[] { 0, step }, new[] { step, 0 }, new[] { 0, -step }, new[] { -step, 0 } };
            return steps[direction];
        }

        private static int LetterCode(string letter) { return char.ToUpperInvariant(letter[0]); }

        /// <summary>An activation shortcut on the same keys would win and leave that direction dead.</summary>
        public bool TypingScrollTakes(KeyCombo combo)
        {
            if (!TypingScrollEnabled || combo.Extra.Length != 0 || combo.Code == 0) return false;
            if (TypingScrollHold == ScrollHold.Custom) return combo.Conflicts(TypingScrollUp) || combo.Conflicts(TypingScrollDown);
            var wanted = TypingScrollHold.Modifiers();
            var held = (wanted & Mods.Shift) != 0 ? combo.Modifiers : combo.Modifiers & ~Mods.Shift;
            return held == wanted && TypingScrollKeys.Letters().Select(LetterCode).Contains(combo.Code);
        }

        /// <summary>Arrow-layer letters that scrolling takes over, so they no longer act as arrows there.</summary>
        public string[] ArrowKeysTakenByScroll
        {
            get
            {
                if (!TypingScrollEnabled || !ArrowLayerEnabled) return new string[0];
                var hold = ArrowHold.Modifier();
                if (TypingScrollHold == ScrollHold.Custom)
                {
                    var taken = new[] { TypingScrollUp, TypingScrollDown }.Where(c => (c.Modifiers & hold) != 0).ToList();
                    return ArrowKeys.Letters().Where(l => taken.Any(c => c.Matches(new KeyPress(l, LetterCode(l), c.Modifiers)))).ToArray();
                }
                if ((TypingScrollHold.Modifiers() & hold) == 0) return new string[0];
                return ArrowKeys.Letters().Where(TypingScrollKeys.Letters().Contains).ToArray();
            }
        }

        /// <summary>
        /// The key to send when the press belongs to the arrow layer. The hold modifier is consumed, so Shift
        /// still selects. A spare Ctrl jumps to the line (or document) start or end, like Command on the Mac.
        /// </summary>
        public KeyCombo ArrowLayerOutput(KeyPress press)
        {
            var hold = ArrowHold.Modifier();
            if (!ArrowLayerEnabled || (press.Modifiers & hold) == 0) return null;
            int direction = Array.IndexOf(ArrowKeys.Letters(), press.Key);
            if (direction < 0) return null;
            var rest = press.Modifiers & ~hold;
            var code = new[] { Vk.Up, Vk.Left, Vk.Down, Vk.Right }[direction];
            if ((rest & Mods.Ctrl) != 0)
            {
                if (code == Vk.Left) { code = Vk.Home; rest &= ~Mods.Ctrl; }
                else if (code == Vk.Right) { code = Vk.End; rest &= ~Mods.Ctrl; }
                else code = code == Vk.Up ? Vk.Home : Vk.End;
            }
            return new KeyCombo(code, rest);
        }
    }

    public static class SettingsFile
    {
        /// <summary>Missing file: writes defaults. Broken JSON: keeps a copy as .invalid before writing defaults.</summary>
        public static Settings Load(string path)
        {
            if (!File.Exists(path))
            {
                var defaults = new Settings();
                Save(defaults, path);
                return defaults;
            }
            string text = null;
            // Antivirus or a backup tool can hold the file for a moment.
            for (int attempt = 0; attempt < 5 && text == null; attempt++)
            {
                if (attempt > 0) System.Threading.Thread.Sleep(200);
                try { text = File.ReadAllText(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (text == null)
            {
                // The person's choices are still in there: run on the defaults, and write nothing over them.
                lock (Unread) Unread.Add(path);
                return new Settings { WelcomeShown = true };
            }
            lock (Unread) Unread.Remove(path);
            try { return Settings.FromJson(text); }
            catch (FormatException)
            {
                try
                {
                    File.WriteAllText(path + ".invalid", text);
                    Save(new Settings(), path);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return new Settings();
            }
        }

        private static readonly HashSet<string> Unread = new HashSet<string>();

        public static bool Save(Settings settings, string path)
        {
            lock (Unread) if (Unread.Contains(path)) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, settings.ToJson());
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
