using System;
using System.Collections.Generic;
using System.Linq;

namespace HacKey.Core
{
    [Flags]
    public enum Mods { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Win = 8 }

    /// <summary>Windows virtual-key codes used by name.</summary>
    public static class Vk
    {
        /// <summary>
        /// Punctuation keys get different codes on different keyboard layouts. Shortcuts follow the physical key,
        /// as on the Mac: translate by scan code to what that key is called on a US keyboard. Letters keep the
        /// code of the letter printed on them.
        /// </summary>
        public static int Physical(int vk, int scan)
        {
            if (!(vk >= 0xBA && vk <= 0xC0) && !(vk >= 0xDB && vk <= 0xDF)) return vk;
            switch (scan)
            {
                case 0x0C: return 0xBD;
                case 0x0D: return 0xBB;
                case 0x1A: return 0xDB;
                case 0x1B: return 0xDD;
                case 0x27: return 0xBA;
                case 0x28: return 0xDE;
                case 0x29: return 0xC0;
                case 0x2B: return 0xDC;
                case 0x33: return 0xBC;
                case 0x34: return 0xBE;
                case 0x35: return 0xBF;
                default: return vk;
            }
        }

        /// <summary>
        /// On French keyboards the key where US has ";" types M. It counts as ";" only when held modifiers make
        /// it one of the given shortcuts, so M stays M everywhere else.
        /// </summary>
        public static bool IsPhysicalSemicolon(int vk, int scan, Mods held, params KeyCombo[] shortcuts)
        {
            return vk == 'M' && scan == 0x27 && held != Mods.None
                && shortcuts.Any(s => s.Code == Semicolon && s.Modifiers == held);
        }

        public const int Back = 0x08, Tab = 0x09, Return = 0x0D, Pause = 0x13, CapsLock = 0x14, Escape = 0x1B, Space = 0x20;
        public const int PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24;
        public const int Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Delete = 0x2E;
        public const int D0 = 0x30, A = 0x41, C = 0x43, H = 0x48, I = 0x49, J = 0x4A, K = 0x4B, L = 0x4C, Q = 0x51, S = 0x53, V = 0x56, W = 0x57, X = 0x58, Y = 0x59, Z = 0x5A;
        public const int LWin = 0x5B, RWin = 0x5C, NumPad0 = 0x60, F1 = 0x70, F4 = 0x73, F24 = 0x87;
        public const int LShift = 0xA0, RShift = 0xA1, LControl = 0xA2, RControl = 0xA3, LAlt = 0xA4, RAlt = 0xA5;
        public const int Semicolon = 0xBA, Minus = 0xBD, Grave = 0xC0, Quote = 0xDE;
        /// <summary>Unassigned code. Sent while a modifier is held so its release opens no menu.</summary>
        public const int Mask = 0xE8;

        public static Mods ModifierOf(int vk)
        {
            switch (vk)
            {
                case LShift: case RShift: case 0x10: return Mods.Shift;
                case LControl: case RControl: case 0x11: return Mods.Ctrl;
                case LAlt: case RAlt: case 0x12: return Mods.Alt;
                case LWin: case RWin: return Mods.Win;
                default: return Mods.None;
            }
        }

        public static bool IsExtended(int vk)
        {
            return (vk >= PageUp && vk <= Down) || vk == Delete || vk == 0x2D || vk == RControl || vk == RAlt || vk == LWin || vk == RWin;
        }
    }

    public sealed class KeyPress
    {
        /// <summary>Lowercased character of the key in the current layout.</summary>
        public readonly string Key;
        public readonly int Code;
        public readonly Mods Modifiers;
        public readonly bool IsRepeat;
        /// <summary>Other ordinary keys being held down, for shortcuts made of several keys.</summary>
        public readonly HashSet<int> Held;
        /// <summary>The Latin letter of this key; labels are Latin letters.</summary>
        public readonly string Latin;

        public KeyPress(string key, int code, Mods modifiers = Mods.None, bool isRepeat = false, IEnumerable<int> held = null, string latin = null)
        {
            Key = key ?? "";
            Code = code;
            Modifiers = modifiers;
            IsRepeat = isRepeat;
            Held = new HashSet<int>(held ?? Enumerable.Empty<int>());
            Latin = latin ?? Key;
        }

        public KeyPress With(Mods modifiers) { return new KeyPress(Key, Code, modifiers, IsRepeat, Held, Latin); }
    }

    public sealed class KeyCombo : IEquatable<KeyCombo>
    {
        /// <summary>Ordinary (non-modifier) keys a shortcut may hold.</summary>
        public const int MaxKeys = 3;

        public readonly int Code;
        public readonly Mods Modifiers;
        public readonly int[] Extra;

        public KeyCombo(int code, Mods modifiers, params int[] extra)
        {
            Code = code;
            Modifiers = modifiers;
            Extra = extra ?? new int[0];
        }

        private HashSet<int> Chord
        {
            get
            {
                var set = new HashSet<int>(Extra);
                if (Code != 0) set.Add(Code);
                return set;
            }
        }

        /// <summary>The press is the start of this several-key shortcut: more keys are still needed.</summary>
        public bool IsStartedBy(KeyPress press)
        {
            if (Extra.Length == 0 || press.Modifiers != Modifiers) return false;
            var held = new HashSet<int>(press.Held) { press.Code };
            return held.IsProperSubsetOf(Chord);
        }

        /// <summary>Two shortcuts clash when one would fire while typing the other.</summary>
        public bool Conflicts(KeyCombo other)
        {
            if (Modifiers != other.Modifiers) return false;
            var mine = Chord;
            var theirs = other.Chord;
            if (mine.Count == 0 || theirs.Count == 0) return false;
            return mine.IsSubsetOf(theirs) || theirs.IsSubsetOf(mine);
        }

        /// <summary>Shortcuts Windows and every app rely on; taking them over would be a trap.</summary>
        public bool IsReserved
        {
            get
            {
                if (Extra.Length != 0 || Code == 0) return false;
                if (Modifiers == Mods.Ctrl)
                    return new[] { Vk.Q, Vk.W, Vk.C, Vk.V, Vk.X, Vk.Z, Vk.A, Vk.S, Vk.Tab, Vk.Space, Vk.Escape }.Contains(Code);
                if (Modifiers == (Mods.Ctrl | Mods.Shift)) return Code == Vk.Tab || Code == Vk.Escape;
                if (Modifiers == Mods.Alt) return Code == Vk.Tab || Code == Vk.F4 || Code == Vk.Escape || Code == Vk.Space;
                if (Modifiers == (Mods.Alt | Mods.Shift)) return Code == Vk.Tab;
                if (Modifiers == (Mods.Ctrl | Mods.Alt)) return Code == Vk.Delete;
                if (Modifiers == Mods.Win) return Code == Vk.L;
                return false;
            }
        }

        public bool Matches(KeyPress press)
        {
            if (press.Modifiers != Modifiers) return false;
            if (Extra.Length != 0)
            {
                var held = new HashSet<int>(press.Held) { press.Code };
                return held.SetEquals(Chord);
            }
            return Code != 0 && press.Code == Code;
        }

        /// <summary>Ctrl, Alt or Win with a key, or a function key. A letter alone or with Shift would hijack typing.</summary>
        public bool IsSafeGlobalShortcut
        {
            get
            {
                if (Code == 0 || Vk.ModifierOf(Code) != Mods.None || IsReserved || Chord.Count > MaxKeys) return false;
                if ((Modifiers & (Mods.Ctrl | Mods.Alt | Mods.Win)) != 0) return true;
                return Extra.Length == 0 && Code >= Vk.F1 && Code <= Vk.F24;
            }
        }

        public static string NameOf(int code)
        {
            if (code >= Vk.A && code <= Vk.Z) return ((char)code).ToString();
            if (code >= Vk.D0 && code <= Vk.D0 + 9) return ((char)code).ToString();
            if (code >= Vk.NumPad0 && code <= Vk.NumPad0 + 9) return "Num " + (code - Vk.NumPad0);
            if (code >= Vk.F1 && code <= Vk.F24) return "F" + (code - Vk.F1 + 1);
            switch (code)
            {
                case Vk.Return: return "Enter";
                case Vk.Tab: return "Tab";
                case Vk.Space: return "Space";
                case Vk.Back: return "Backspace";
                case Vk.Escape: return "Esc";
                case Vk.Left: return "Left";
                case Vk.Up: return "Up";
                case Vk.Right: return "Right";
                case Vk.Down: return "Down";
                case Vk.Home: return "Home";
                case Vk.End: return "End";
                case Vk.PageUp: return "PgUp";
                case Vk.PageDown: return "PgDn";
                case Vk.Delete: return "Delete";
                case Vk.Semicolon: return ";";
                case Vk.Quote: return "'";
                case Vk.Grave: return "`";
                case Vk.Minus: return "-";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xDB: return "[";
                case 0xDC: return "\\";
                case 0xDD: return "]";
                default: return "key " + code;
            }
        }

        public static string NameOf(Mods modifiers)
        {
            var parts = new List<string>();
            if ((modifiers & Mods.Win) != 0) parts.Add("Win");
            if ((modifiers & Mods.Ctrl) != 0) parts.Add("Ctrl");
            if ((modifiers & Mods.Alt) != 0) parts.Add("Alt");
            if ((modifiers & Mods.Shift) != 0) parts.Add("Shift");
            return string.Join("+", parts);
        }

        /// <summary>Menu-style text such as "Ctrl+Shift+K".</summary>
        public string Display
        {
            get
            {
                var parts = new List<string>();
                if (Modifiers != Mods.None) parts.Add(NameOf(Modifiers));
                parts.Add(NameOf(Code));
                parts.AddRange(Extra.Select(NameOf));
                return string.Join("+", parts);
            }
        }

        public bool Equals(KeyCombo other)
        {
            return other != null && Code == other.Code && Modifiers == other.Modifiers && Extra.SequenceEqual(other.Extra);
        }
        public override bool Equals(object obj) { return Equals(obj as KeyCombo); }
        public override int GetHashCode() { return Code * 31 + (int)Modifiers; }
        public override string ToString() { return Display; }
    }
}
