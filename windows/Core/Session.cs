using System;
using System.Collections.Generic;
using System.Linq;

namespace HacKey.Core
{
    public enum Mode { Idle, Click, Scroll }
    public enum ClickKind { Left, Right, Command, Double }

    public struct Item
    {
        /// <summary>A file in Explorer or on the desktop: it needs a double-click.</summary>
        public const string Openable = "Openable";
        /// <summary>Roles you type into. Clicking one ends Click mode so the next keys go to the field.</summary>
        public static readonly string[] TextInputRoles = { "Edit", "ComboBox", "Document" };

        public string Title, Role, Label;
        public Item(string title, string role, string label) { Title = title ?? ""; Role = role ?? ""; Label = label ?? ""; }
    }

    public enum EffectKind { Scan, Rescan, Render, Hide, Click, FocusScrollArea, Scroll, AutoClick }

    public sealed class Effect : IEquatable<Effect>
    {
        public readonly EffectKind Kind;
        public readonly Mode Mode;
        public readonly int Index, Dx, Dy;
        public readonly ClickKind Click;

        private Effect(EffectKind kind, Mode mode = Mode.Idle, int index = 0, ClickKind click = ClickKind.Left, int dx = 0, int dy = 0)
        {
            Kind = kind; Mode = mode; Index = index; Click = click; Dx = dx; Dy = dy;
        }

        public static Effect Scan(Mode mode) { return new Effect(EffectKind.Scan, mode); }
        public static Effect Rescan(Mode mode) { return new Effect(EffectKind.Rescan, mode); }
        public static readonly Effect Render = new Effect(EffectKind.Render);
        public static readonly Effect Hide = new Effect(EffectKind.Hide);
        public static Effect Clicking(int index, ClickKind kind) { return new Effect(EffectKind.Click, index: index, click: kind); }
        public static Effect Focus(int index) { return new Effect(EffectKind.FocusScrollArea, index: index); }
        /// <summary>Positive dy scrolls up, positive dx scrolls left (as on the Mac).</summary>
        public static Effect Scroll(int dx, int dy) { return new Effect(EffectKind.Scroll, dx: dx, dy: dy); }
        /// <summary>After a short pause, call Session.AutoClick(version).</summary>
        public static Effect Auto(int version) { return new Effect(EffectKind.AutoClick, index: version); }

        public bool Equals(Effect o)
        {
            return o != null && Kind == o.Kind && Mode == o.Mode && Index == o.Index && Click == o.Click && Dx == o.Dx && Dy == o.Dy;
        }
        public override bool Equals(object obj) { return Equals(obj as Effect); }
        public override int GetHashCode() { return (int)Kind * 397 ^ Index; }
        public override string ToString() { return Kind + "(" + Mode + "," + Index + "," + Click + "," + Dx + "," + Dy + ")"; }
    }

    public struct Response
    {
        /// <summary>True if the key must not reach other apps.</summary>
        public bool Consumed;
        public List<Effect> Effects;
        public Response(bool consumed, params Effect[] effects) { Consumed = consumed; Effects = effects.ToList(); }
        public Response(bool consumed, IEnumerable<Effect> effects) { Consumed = consumed; Effects = effects.ToList(); }
    }

    /// <summary>All keyboard behaviour, free of Windows APIs so it can be tested anywhere.</summary>
    public sealed class Session
    {
        public Settings Settings;
        public Mode Mode { get; private set; }
        public List<Item> Items { get; private set; }
        /// <summary>Indices into Items currently shown, best match first.</summary>
        public List<int> Visible { get; private set; }
        public string Query { get; private set; }
        public string LabelBuffer { get; private set; }
        private string _latinQuery = "";
        private int _focus;
        private int _queryVersion;
        private bool _focusChosen;
        private bool _loaded;
        private Mods? _pendingReturn;

        public Session(Settings settings = null)
        {
            Settings = settings ?? new Settings();
            Items = new List<Item>();
            Visible = new List<int>();
            Query = "";
            LabelBuffer = "";
        }

        /// <summary>True when the labels may be swapped for fresh ones: nothing typed or chosen yet.</summary>
        public bool CanRefresh { get { return Mode == Mode.Click && _loaded && Query.Length == 0 && LabelBuffer.Length == 0 && !_focusChosen; } }

        public int? FocusedIndex { get { return _focus >= 0 && _focus < Visible.Count ? Visible[_focus] : (int?)null; } }

        /// <summary>The app or window changed. Continuous Click mode labels the new one; anything else ends.</summary>
        public List<Effect> Follow()
        {
            if (!Settings.ContinuousMode || Mode != Mode.Click) return Deactivate();
            var effects = Deactivate();
            Mode = Mode.Click;
            effects.Add(Effect.Rescan(Mode.Click));
            return effects;
        }

        /// <summary>The page moved under the badges: take them down and label it again.</summary>
        public List<Effect> Relabel()
        {
            if (Mode != Mode.Click) return new List<Effect>();
            var effects = Deactivate();
            Mode = Mode.Click;
            effects.Add(Effect.Rescan(Mode.Click));
            return effects;
        }

        /// <summary>canActivate is asked only for activation shortcuts: the check is too slow for every key.</summary>
        public Response Handle(KeyPress press, Func<bool> canActivate = null)
        {
            var can = canActivate ?? (() => true);
            var target = ActivationMode(press);
            if (target != null)
            {
                if (press.IsRepeat) return new Response(true);
                if (Mode == target.Value) return new Response(true, Deactivate());
                return Activate(target.Value, can());
            }
            // The first keys of a several-key shortcut must not reach the app or the search.
            var shortcuts = new List<KeyCombo> { Settings.ClickPrimary, Settings.ClickSecondary };
            if (Settings.ScrollModeEnabled) shortcuts.Add(Settings.Scroll);
            if (shortcuts.Any(s => s.IsStartedBy(press)) && (Mode != Mode.Idle || can())) return new Response(true);

            switch (Mode)
            {
                case Mode.Click: return HandleClick(press);
                case Mode.Scroll: return HandleScroll(press);
                default: return new Response(false);
            }
        }

        public Response Activate(Mode target, bool canActivate = true)
        {
            if (!canActivate || target == Mode.Idle) return new Response(false, Deactivate());
            var effects = Deactivate();
            Mode = target;
            effects.Add(Effect.Scan(target));
            return new Response(true, effects);
        }

        public List<Effect> Load(IEnumerable<Item> newItems)
        {
            if (Mode == Mode.Idle) return new List<Effect>();
            Items = newItems.ToList();
            _loaded = true;
            // Nothing to pick: stay out of the way instead of silently swallowing every key.
            if (Items.Count == 0) return Deactivate();
            ApplyQuery();
            if (Mode == Mode.Click && _pendingReturn != null)
            {
                var modifiers = _pendingReturn.Value;
                _pendingReturn = null;
                var chosen = FocusedIndex;
                if (chosen != null) return Click(chosen.Value, modifiers).Effects;
            }
            _pendingReturn = null;
            if (Mode == Mode.Click && Settings.LabelsOnlyMode && Query.Length > 0)
            {
                int index = Items.FindIndex(i => i.Label == _latinQuery);
                if (index >= 0) return Click(index, Mods.None).Effects;
            }
            if (Mode == Mode.Scroll && FocusedIndex != null) return new List<Effect> { Effect.Focus(FocusedIndex.Value), Effect.Render };
            var effects = new List<Effect> { Effect.Render };
            effects.AddRange(AutoClickTimer());
            return effects;
        }

        public List<Effect> Deactivate()
        {
            bool wasActive = Mode != Mode.Idle;
            _loaded = false;
            _pendingReturn = null;
            Mode = Mode.Idle;
            Items = new List<Item>();
            Visible = new List<int>();
            Query = "";
            _latinQuery = "";
            LabelBuffer = "";
            _focus = 0;
            _focusChosen = false;
            return wasActive ? new List<Effect> { Effect.Hide } : new List<Effect>();
        }

        private Mode? ActivationMode(KeyPress press)
        {
            if (Settings.ClickPrimary.Matches(press) || Settings.ClickSecondary.Matches(press)) return Mode.Click;
            if (Settings.ScrollModeEnabled && Settings.Scroll.Matches(press)) return Mode.Scroll;
            return null;
        }

        /// <summary>Keys that behave the same in both modes. Null if not one of them.</summary>
        private Response? HandleCommon(KeyPress press)
        {
            var mods = press.Modifiers;
            bool alt = (mods & Mods.Alt) != 0;
            // Alt+Tab, Alt+F4, Alt+Space, Alt+Esc belong to Windows.
            bool altSystem = alt && (press.Code == Vk.Tab || press.Code == Vk.Space || press.Code == Vk.Escape || (press.Code >= Vk.F1 && press.Code <= Vk.F24));
            var noShift = mods & ~Mods.Shift;
            if (press.Code == Vk.Escape && !altSystem && (mods & (Mods.Ctrl | Mods.Win)) == 0) return new Response(true, Deactivate());
            if (press.Code == Vk.Tab && (mods & ~Mods.Shift) == 0) return MoveFocus((mods & Mods.Shift) != 0 ? -1 : 1);
            if (press.Code == Vk.Y && mods == Mods.Ctrl) return MoveFocus(-1);
            bool commandClick = Mode == Mode.Click && mods == Mods.Ctrl && press.Code == Vk.Return;
            // Switching app, window, tab or desktop keeps continuous mode going.
            bool switching = (noShift == Mods.Alt && press.Code == Vk.Tab)
                || (noShift == Mods.Ctrl && press.Code == Vk.Tab)
                || (noShift == (Mods.Ctrl | Mods.Win) && (press.Code == Vk.Left || press.Code == Vk.Right));
            if (switching && Settings.ContinuousMode && Mode == Mode.Click) return new Response(false, Follow());
            // Never trap system shortcuts.
            if (altSystem || ((mods & (Mods.Ctrl | Mods.Win)) != 0 && !commandClick)) return new Response(false, Deactivate());
            return null;
        }

        private Response HandleClick(KeyPress press)
        {
            var common = HandleCommon(press);
            if (common != null) return common.Value;
            // A held key (often the shortcut's own letter) must not fill the search. Backspace may repeat.
            if (press.IsRepeat && press.Code != Vk.Back) return new Response(true);

            if (press.Code == Vk.Return)
            {
                // Nothing typed and nothing chosen with Tab: Enter would click whatever label is first.
                if (Query.Length == 0 && !_focusChosen) return new Response(true);
                if (!_loaded) { _pendingReturn = press.Modifiers; return new Response(true); }
                var index = FocusedIndex;
                return index == null ? new Response(true) : Click(index.Value, press.Modifiers);
            }
            if (press.Code == Vk.Back)
            {
                LabelBuffer = "";
                if (Query.Length == 0) return new Response(true);
                Query = Query.Substring(0, Query.Length - 1);
                _latinQuery = _latinQuery.Substring(0, Math.Max(0, _latinQuery.Length - 1));
                _pendingReturn = null;
                ApplyQuery();
                return Rendered();
            }
            if (press.Key.Length == 0 || press.Latin.Length == 0) return new Response(true);
            char character = press.Key[0], latin = press.Latin[0];

            if ((press.Modifiers & Mods.Alt) != 0)
            {
                if (!char.IsLetter(latin)) return new Response(true);
                LabelBuffer += latin;
                foreach (var i in Visible)
                    if (Items[i].Label == LabelBuffer) return Click(i, press.Modifiers);
                int position = Visible.FindIndex(i => Items[i].Label.StartsWith(LabelBuffer, StringComparison.Ordinal));
                if (position >= 0) { _focus = position; return new Response(true, Effect.Render); }
                LabelBuffer = "";
                return new Response(true);
            }

            LabelBuffer = "";
            // Labels are letters only, so labels-only mode ignores everything else.
            bool wanted = Settings.LabelsOnlyMode ? char.IsLetter(latin) : char.IsLetterOrDigit(character) || " _-./".IndexOf(character) >= 0;
            if (!wanted) return new Response(true);
            Query += Settings.LabelsOnlyMode ? latin : character;
            _latinQuery += latin;
            ApplyQuery();
            // Keystroke-only: a complete label clicks at once, no Enter needed.
            if (Settings.LabelsOnlyMode && _loaded)
            {
                int index = Items.FindIndex(i => i.Label == _latinQuery);
                if (index >= 0) return Click(index, press.Modifiers);
            }
            return Rendered();
        }

        private Response Rendered()
        {
            var effects = new List<Effect> { Effect.Render };
            effects.AddRange(AutoClickTimer());
            return new Response(true, effects);
        }

        private List<Effect> AutoClickTimer()
        {
            _queryVersion++;
            var effects = new List<Effect>();
            if (!Settings.ReturnToClick && !Settings.LabelsOnlyMode && _loaded && Query.Length > 0) effects.Add(Effect.Auto(_queryVersion));
            return effects;
        }

        /// <summary>Clicks what Enter would click, but only when it is clear: one match left, or the typed letters are its label.</summary>
        public List<Effect> AutoClick(int version)
        {
            var index = FocusedIndex;
            if (Mode != Mode.Click || !_loaded || version != _queryVersion || Query.Length == 0 || index == null
                || !(Visible.Count == 1 || Items[index.Value].Label == _latinQuery)) return new List<Effect>();
            return Click(index.Value, Mods.None).Effects;
        }

        private Response HandleScroll(KeyPress press)
        {
            var common = HandleCommon(press);
            if (common != null) return common.Value;

            int digit = -1;
            if (press.Code >= Vk.D0 && press.Code <= Vk.D0 + 9) digit = press.Code - Vk.D0;
            else if (press.Code >= Vk.NumPad0 && press.Code <= Vk.NumPad0 + 9) digit = press.Code - Vk.NumPad0;
            if (digit >= 0)
            {
                if (digit >= Visible.Count) return new Response(true);
                _focus = digit;
                return new Response(true, Effect.Focus(Visible[digit]), Effect.Render);
            }

            var arrows = new[] { Vk.Up, Vk.Left, Vk.Down, Vk.Right };
            int direction = Array.IndexOf(arrows, press.Code);
            if (direction < 0) direction = Array.IndexOf(Settings.ScrollKeys.Letters(), press.Key);
            if (direction < 0) return new Response(true);
            int step = (press.Modifiers & Mods.Shift) != 0 ? Settings.ScrollSpeed * 10 : Settings.ScrollSpeed;
            var deltas = new[] { new[] { 0, step }, new[] { step, 0 }, new[] { 0, -step }, new[] { -step, 0 } };
            return new Response(true, Effect.Scroll(deltas[direction][0], deltas[direction][1]));
        }

        private Response Click(int index, Mods modifiers)
        {
            ClickKind kind;
            if ((modifiers & Mods.Shift) != 0) kind = ClickKind.Right;
            else if ((modifiers & Mods.Ctrl) != 0) kind = ClickKind.Command;
            else if (Items[index].Role == Item.Openable) kind = ClickKind.Double;
            else kind = ClickKind.Left;
            // Continuous mode keeps going after a click, except into a text field: there you want to type.
            bool keep = Settings.ContinuousMode && Mode == Mode.Click && !Item.TextInputRoles.Contains(Items[index].Role);
            var current = Mode;
            // The click comes first: its effect needs the current targets.
            var effects = new List<Effect> { Effect.Clicking(index, kind) };
            effects.AddRange(Deactivate());
            if (keep) { Mode = current; effects.Add(Effect.Rescan(current)); }
            return new Response(true, effects);
        }

        private Response MoveFocus(int delta)
        {
            LabelBuffer = "";
            if (Visible.Count == 0) return new Response(true);
            _focusChosen = true;
            _focus = (_focus + delta + Visible.Count) % Visible.Count;
            var effects = new List<Effect> { Effect.Render };
            if (Mode == Mode.Scroll && FocusedIndex != null) effects.Insert(0, Effect.Focus(FocusedIndex.Value));
            return new Response(true, effects);
        }

        private void ApplyQuery()
        {
            _focus = 0;
            var needle = Query.ToLowerInvariant();
            if (needle.Length == 0) { Visible = Enumerable.Range(0, Items.Count).ToList(); return; }
            // Typing a badge's letters picks that element first; names come next; label prefixes last.
            var ranked = new List<int[]>();
            for (int index = 0; index < Items.Count; index++)
            {
                var item = Items[index];
                var label = item.Label.ToLowerInvariant();
                if (label == _latinQuery) { ranked.Add(new[] { -1, 0, index }); continue; }
                var rank = Settings.LabelsOnlyMode ? null : Fuzzy.Rank(item.Title, needle);
                if (rank != null) ranked.Add(new[] { rank.Value, item.Title.Length, index });
                else if (label.StartsWith(_latinQuery, StringComparison.Ordinal)) ranked.Add(new[] { 6, 0, index });
            }
            Visible = ranked.OrderBy(r => r[0]).ThenBy(r => r[1]).ThenBy(r => r[2]).Select(r => r[2]).ToList();
        }
    }
}
