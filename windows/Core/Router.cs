using System;
using System.Collections.Generic;
using System.Linq;

namespace HacKey.Core
{
    public enum ShortcutSlot { Click, Scroll, ScrollUp, ScrollDown }

    /// <summary>What the keyboard hook must do about one key event.</summary>
    public sealed class Outcome
    {
        /// <summary>Do not pass the event on.</summary>
        public bool Swallow;
        /// <summary>Send the unused key now, so releasing the held modifier opens no menu.</summary>
        public bool Mask;
        public List<Effect> Effects = new List<Effect>();
        /// <summary>A key to type in place of this one (the arrow layer).</summary>
        public KeyCombo Send;
        /// <summary>Something to tell the user for a moment.</summary>
        public string Notice;
        /// <summary>Caps Lock acting as Alt: true press Alt, false release it.</summary>
        public bool? InjectAlt;
        /// <summary>A tapped Alt whose release must be replaced by a masked one, or the app opens its menu bar.</summary>
        public int? ReleaseModifier;
        /// <summary>A shortcut was recorded or refused: refresh the panel and save.</summary>
        public bool RecordingChanged;
        public Settings NewSettings;
    }

    /// <summary>Turns raw key events into session decisions. Pure, so the hook stays tiny and testable.</summary>
    public sealed class Router
    {
        public readonly Session Session;
        /// <summary>Character the key types without modifiers in the current layout, or "".</summary>
        public Func<int, string> CharOf = DefaultChar;
        public Func<bool> CanActivate = () => true;
        /// <summary>The app in front is one HacKey is turned off in.</summary>
        public Func<bool> AppIgnored = () => false;
        /// <summary>Optional check that a tracked modifier is still physically down (releases can be missed).</summary>
        public Func<int, bool> StillDown;

        private readonly HashSet<int> _modifierKeys = new HashSet<int>();
        private readonly HashSet<int> _down = new HashSet<int>();
        private readonly HashSet<int> _swallowed = new HashSet<int>();
        private readonly ModifierTap _tap = new ModifierTap(Mods.Alt);
        private Mods _lingering;
        private double _activatedAt = -100;
        /// <summary>The key of the second Click shortcut while it is held as an arrow.</summary>
        private int _arrowing;
        private bool _altGr;
        private bool _capsHeld;
        private bool _capsSwitch;
        /// <summary>Keys the app in front saw go down: it must see them come up.</summary>
        private readonly HashSet<int> _passed = new HashSet<int>();

        public ShortcutSlot? Recording { get; private set; }
        public string RecordingHint { get; private set; }
        private readonly List<KeyPress> _recorded = new List<KeyPress>();

        public Router(Session session) { Session = session; }

        private Settings Settings { get { return Session.Settings; } }

        public static string DefaultChar(int vk)
        {
            if (vk >= Vk.A && vk <= Vk.Z) return ((char)(vk + 32)).ToString();
            if (vk >= Vk.D0 && vk <= Vk.D0 + 9) return ((char)vk).ToString();
            if (vk >= Vk.NumPad0 && vk <= Vk.NumPad0 + 9) return (vk - Vk.NumPad0).ToString();
            switch (vk)
            {
                case Vk.Space: return " ";
                case Vk.Minus: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                default: return "";
            }
        }

        public Mods Modifiers
        {
            get
            {
                var mods = Mods.None;
                foreach (var vk in _modifierKeys) mods |= Vk.ModifierOf(vk);
                if (_altGr && _modifierKeys.Contains(Vk.RAlt)) mods |= Mods.Ctrl;
                if (_capsHeld) mods |= Mods.Alt;
                return mods;
            }
        }

        /// <summary>The physical modifier keys held, so injected input can lift and restore them.</summary>
        public List<int> HeldModifierKeys
        {
            get
            {
                var keys = _modifierKeys.ToList();
                if (_capsHeld && !keys.Contains(Vk.LAlt)) keys.Add(Vk.LAlt);
                return keys;
            }
        }

        /// <summary>Releases were missed (lock screen, secure desktop): forget everything held.</summary>
        public void Reset()
        {
            _modifierKeys.Clear();
            _down.Clear();
            _swallowed.Clear();
            _passed.Clear();
            _tap.Change(Mods.None, -100);
            _altGr = false;
            _capsHeld = false;
            _capsSwitch = false;
            _lingering = Mods.None;
        }

        public void StartRecording(ShortcutSlot? slot)
        {
            Recording = slot;
            RecordingHint = null;
            _recorded.Clear();
        }

        /// <summary>Caps Lock is down and acting as Alt.</summary>
        public bool CapsHeld { get { return _capsHeld; } }

        /// <summary>A click or wheel turn: whatever is held is part of a combination.</summary>
        public void PointerUsed() { _tap.Interrupt(); }

        public Outcome Key(int vk, int scanCode, bool down, double time)
        {
            var outcome = new Outcome();
            // AltGr arrives as a made-up Left Ctrl followed by Right Alt.
            if (vk == Vk.LControl && scanCode == 0x21D) { _altGr = down; return outcome; }

            if (vk == Vk.CapsLock && Settings.CapsLockAsOption)
            {
                outcome.Swallow = true;
                if (down == _capsHeld) return outcome;
                _capsHeld = down;
                outcome.InjectAlt = down;
                ModifiersChanged(outcome, time);
                return outcome;
            }

            if (vk == Vk.CapsLock && Settings.CapsLockTogglesArrows)
            {
                outcome.Swallow = true;
                _tap.Interrupt();
                // Once per press: a held key repeats.
                if (down && !_capsSwitch && Recording == null)
                {
                    var updated = Settings.Clone();
                    updated.ArrowLayerEnabled = !updated.ArrowLayerEnabled;
                    outcome.NewSettings = updated;
                    outcome.Notice = updated.ArrowLayerEnabled ? "Arrow keys on" : "Arrow keys off";
                }
                _capsSwitch = down;
                return outcome;
            }

            if (Vk.ModifierOf(vk) != Mods.None)
            {
                if (down) _modifierKeys.Add(vk); else _modifierKeys.Remove(vk);
                ModifiersChanged(outcome, time);
                if (!down && Vk.ModifierOf(vk) == Mods.Alt && outcome.Effects.Count > 0)
                {
                    outcome.Swallow = true;
                    outcome.ReleaseModifier = vk;
                }
                return outcome;
            }

            if (StillDown != null) _modifierKeys.RemoveWhere(k => !StillDown(k));

            if (!down)
            {
                _down.Remove(vk);
                if (Recording != null) FinishRecording(vk, outcome);
                bool seen = _passed.Remove(vk);
                outcome.Swallow = _swallowed.Remove(vk) && !seen;
                return outcome;
            }

            _tap.Interrupt();
            var mods = Modifiers;
            bool repeat = _down.Contains(vk);
            // Several-key shortcuts need a modifier, so plain typing also clears anything left stale.
            if (mods == Mods.None) _down.Clear();
            var character = CharOf(vk) ?? "";
            character = character.ToLowerInvariant();
            if (character == "-" && (mods & Mods.Shift) != 0) character = "_";
            // French and others type digits with Shift: the key itself says which one.
            if ((mods & Mods.Shift) != 0 && vk >= '0' && vk <= '9' && !(character.Length == 1 && char.IsDigit(character[0]))) character = ((char)vk).ToString();
            var latin = vk >= Vk.A && vk <= Vk.Z ? ((char)(vk + 32)).ToString() : character;
            var press = new KeyPress(character, vk, mods, repeat, _down.Where(k => k != vk).ToList(), latin);
            _down.Add(vk);

            bool consumed = Decide(press, time, outcome);
            if (consumed)
            {
                _swallowed.Add(vk);
                outcome.Swallow = true;
                outcome.Mask = mods != Mods.None;
                return outcome;
            }
            // Repeats of a swallowed key (Enter or Esc held a moment) must not reach the app.
            if (repeat) outcome.Swallow = _swallowed.Contains(vk);
            else _swallowed.Remove(vk);
            if (!outcome.Swallow) _passed.Add(vk);
            return outcome;
        }

        private void ModifiersChanged(Outcome outcome, double time)
        {
            var mods = Modifiers;
            _lingering &= mods;
            if (!_tap.Change(mods, time) || !Settings.OptionTapClick || Recording != null) return;
            if (Session.Mode == Mode.Click) { outcome.Effects.AddRange(Session.Deactivate()); return; }
            _lingering = Mods.None;
            _activatedAt = time;
            outcome.Effects.AddRange(Session.Activate(Mode.Click, CanActivate()).Effects);
        }

        private bool Decide(KeyPress original, double time, Outcome outcome)
        {
            if (Recording != null)
            {
                if (original.Code == Vk.Escape) { StartRecording(null); outcome.RecordingChanged = true; return true; }
                if (!original.IsRepeat && _recorded.Count <= KeyCombo.MaxKeys) _recorded.Add(original);
                return true;
            }
            var press = original;
            var settings = Settings;
            // The second Click shortcut is not shown anywhere: it gives way to arrow keys the person switched on.
            // Holding the press that just closed Click mode must not start typing arrows.
            if (!original.IsRepeat) _arrowing = 0;
            if (Session.Mode == Mode.Idle && (!original.IsRepeat || _arrowing == original.Code)
                && settings.ClickSecondary.Matches(original) && !settings.ClickPrimary.Matches(original))
            {
                var arrow = settings.ArrowLayerOutput(original);
                if (arrow != null && !AppIgnored()) { _arrowing = original.Code; outcome.Send = arrow; return true; }
            }
            var shortcuts = new List<KeyCombo> { settings.ClickPrimary, settings.ClickSecondary };
            if (settings.ScrollModeEnabled) shortcuts.Add(settings.Scroll);
            // Right after the shortcut people still hold Ctrl+Shift while typing; ignore those until released.
            if (shortcuts.Any(s => s.Matches(original) || s.IsStartedBy(original)))
            {
                _lingering = original.Modifiers;
                _activatedAt = time;
            }
            else if (Session.Mode != Mode.Idle)
            {
                _lingering &= original.Modifiers;
                // Enter with Ctrl or Shift stays a ctrl- or right-click, and Alt picks labels.
                if (time - _activatedAt < 0.9 && original.Code != Vk.Return)
                    press = original.With(original.Modifiers & ~(_lingering & ~Mods.Alt));
            }
            // Scroll keys are not label letters.
            var step = Session.Mode != Mode.Scroll ? settings.TypingScroll(original) : null;
            if (step != null && !AppIgnored())
            {
                outcome.Effects.Add(Effect.Scroll(step[0], step[1]));
                outcome.Effects.AddRange(Session.Relabel());
                return true;
            }
            var response = Session.Handle(press, CanActivate);
            outcome.Effects.AddRange(response.Effects);
            // Arrow layer: only while typing normally, and not in apps HacKey is turned off in.
            if (!response.Consumed && Session.Mode == Mode.Idle)
            {
                var arrow = settings.ArrowLayerOutput(original);
                if (arrow != null && !AppIgnored()) { outcome.Send = arrow; return true; }
            }
            return response.Consumed;
        }

        private void FinishRecording(int released, Outcome outcome)
        {
            var slot = Recording.Value;
            if (_recorded.Count == 0 || !_recorded.Any(p => p.Code == released)) return;
            var mods = _recorded.Aggregate(Mods.None, (m, p) => m | p.Modifiers);
            var combo = new KeyCombo(_recorded[0].Code, mods, _recorded.Skip(1).Select(p => p.Code).ToArray());
            var current = Settings;
            bool typing = slot == ShortcutSlot.ScrollUp || slot == ShortcutSlot.ScrollDown;
            var others = new List<KeyCombo>();
            switch (slot)
            {
                case ShortcutSlot.Click: others.Add(current.Scroll); break;
                case ShortcutSlot.Scroll: others.Add(current.ClickPrimary); others.Add(current.ClickSecondary); break;
                default:
                    others.Add(current.ClickPrimary); others.Add(current.ClickSecondary); others.Add(current.Scroll);
                    others.Add(slot == ShortcutSlot.ScrollUp ? current.TypingScrollDown : current.TypingScrollUp);
                    break;
            }
            if (!typing && current.TypingScrollEnabled && current.TypingScrollHold == ScrollHold.Custom)
            {
                others.Add(current.TypingScrollUp);
                others.Add(current.TypingScrollDown);
            }
            string reason = null;
            if (combo.IsReserved) reason = combo.Display + " belongs to Windows and its apps.";
            else if (!combo.IsSafeGlobalShortcut) reason = "Hold Ctrl, Alt, Win or Shift with it, and use at most " + KeyCombo.MaxKeys + " other keys.";
            else if (typing && (combo.Extra.Length != 0 || (combo.Modifiers & ~Mods.Shift) == 0)) reason = "Use one key with Ctrl, Alt or Win.";
            else if (others.Any(o => o.Conflicts(combo))) reason = combo.Display + " clashes with another HacKey shortcut.";
            else if (!typing && current.TypingScrollTakes(combo)) reason = combo.Display + " already scrolls while typing.";
            _recorded.Clear();
            outcome.RecordingChanged = true;
            if (reason != null) { RecordingHint = reason; return; }
            var updated = current.Clone();
            switch (slot)
            {
                // A shortcut of your own replaces both defaults: the old alternate must not stay live unseen.
                case ShortcutSlot.Click: updated.ClickPrimary = combo; updated.ClickSecondary = combo; break;
                case ShortcutSlot.Scroll: updated.Scroll = combo; break;
                case ShortcutSlot.ScrollUp: updated.TypingScrollUp = combo; break;
                default: updated.TypingScrollDown = combo; break;
            }
            Recording = null;
            outcome.NewSettings = updated;
        }
    }
}
