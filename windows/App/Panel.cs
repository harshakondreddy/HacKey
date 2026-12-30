using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using HacKey.Core;

namespace HacKey
{
    /// <summary>The panel opened from the notification-area icon.</summary>
    internal sealed class Panel : Form
    {
        private readonly Controller _controller;
        public Action CheckForUpdates, Quit, RestartForAdmin;
        private double _scale = 1;
        private bool _prompting;
        private Theme _theme;
        private readonly List<KeyValuePair<int, string>> _icons = new List<KeyValuePair<int, string>>();
        private static readonly Bitmap Logo = LoadLogo();
        private readonly System.Windows.Forms.Panel _body = new System.Windows.Forms.Panel { AutoScroll = true, Dock = DockStyle.Fill };
        private int _y;
        private readonly Dictionary<Tuple<int, FontStyle>, Font> _fonts = new Dictionary<Tuple<int, FontStyle>, Font>();
        private readonly ToolTip _tips = new ToolTip();

        private static readonly Tuple<string, int>[] Speeds =
            { Tuple.Create("Slow", 60), Tuple.Create("Normal", 120), Tuple.Create("Fast", 240), Tuple.Create("Very fast", 480) };

        public Panel(Controller controller)
        {
            _controller = controller;
            Text = "HacKey";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            Controls.Add(_body);
            _controller.SettingsChanged += () => { if (Visible) Rebuild(); };
        }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80; p.ClassStyle |= 0x20000; return p; }
        }

        private static Bitmap LoadLogo()
        {
            using (var icon = Program.AppIcon(new Size(64, 64))) return icon.ToBitmap();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.RoundWindow(Handle);
        }

        private int S(int value) { return (int)Math.Round(value * _scale); }

        public void Toggle()
        {
            if (Visible) { HidePanel("toggled"); return; }
            var cursor = Cursor.Position;
            var area = Screen.FromPoint(cursor).WorkingArea;
            _scale = Native.ScaleAt(cursor.X, cursor.Y);
            // "Show desktop" and friends can leave it minimised, where new bounds are ignored.
            WindowState = FormWindowState.Normal;
            Windows10.LookAtLoginAgain();
            Rebuild();
            int height = Math.Min(_y + S(2), area.Height - S(16));
            Bounds = new Rectangle(area.Right - S(376) - S(8), area.Bottom - height - S(8), S(376), height);
            Show();
            Native.SetForegroundWindow(Handle);
            Activate();
            // Nothing picked until the person picks it: not a highlighted drop-down on every open.
            ActiveControl = null;
            Log.Line("panel shown at " + Bounds + ", in front: " + (Native.GetForegroundWindow() == Handle));
        }

        private int _lostAt = int.MinValue / 2;

        /// <summary>
        /// A click on the tray icon. Pressing on it already took the focus and closed an open panel, so
        /// letting go must not open it again.
        /// </summary>
        public void ToggleFromTray()
        {
            if (!Visible && unchecked(Environment.TickCount - _lostAt) < 600) { _lostAt = int.MinValue / 2; return; }
            Toggle();
        }

        public void HidePanel(string why)
        {
            if (why.StartsWith("lost focus to explorer")) _lostAt = Environment.TickCount;
            Log.Line("panel hidden: " + why);
            // A half-finished shortcut capture must not outlive the panel.
            _controller.Record(null);
            Hide();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // Rebuilding after a change can report a deactivation while the panel is still in front:
            // decide once things have settled, or every switch would close the panel.
            BeginInvoke((Action)(() =>
            {
                var front = Native.GetForegroundWindow();
                if (_prompting || !Visible || front == Handle) return;
                // Replacing the control that had the keyboard can leave a hidden window of ours in front: take it back.
                if (front != IntPtr.Zero && Native.ProcessOf(front) == System.Diagnostics.Process.GetCurrentProcess().Id) Activate();
                else HidePanel("lost focus to " + Native.ProgramOf(front));
            }));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var list = ActiveControl as ComboBox;
            if (e.KeyCode == Keys.Escape && (list == null || !list.DroppedDown)) HidePanel("Esc");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel("closed"); }
            base.OnFormClosing(e);
        }

        /// <summary>The panel is rebuilt after every change: the same few fonts serve every time.</summary>
        private Font Px(float size, FontStyle style = FontStyle.Regular)
        {
            var key = Tuple.Create((int)Math.Round(size * _scale * 10), style);
            Font font;
            if (!_fonts.TryGetValue(key, out font)) _fonts[key] = font = new Font(Theme.TextFont, (float)(size * _scale), style, GraphicsUnit.Pixel);
            return font;
        }

        public void Rebuild()
        {
            var appearance = _controller.Settings.Appearance;
            _theme = new Theme(appearance == AppearanceMode.Dark || appearance == AppearanceMode.System && Windows10.DarkTheme);
            var scroll = _body.AutoScrollPosition;
            // Keyboard and screen-reader users stay on the control they just used.
            var had = Visible ? FocusKey(ActiveControl) : null;
            SuspendLayout();
            _body.SuspendLayout();
            // The tooltip would otherwise hold on to every button ever shown.
            _tips.RemoveAll();
            foreach (var old in _body.Controls.Cast<Control>().ToList()) { _body.Controls.Remove(old); old.Dispose(); }
            _body.AutoScrollPosition = System.Drawing.Point.Empty;
            BackColor = _theme.Back;
            _body.BackColor = _theme.Back;
            Build();
            _body.ResumeLayout();
            ResumeLayout();
            if (Visible) FitHeight();
            if (had != null)
            {
                var again = Inside(_body).FirstOrDefault(c => FocusKey(c) == had);
                if (again != null) ActiveControl = again;
            }
            _body.AutoScrollPosition = new System.Drawing.Point(0, -scroll.Y);
            // Or a dark panel gets a white scroll bar.
            Native.SetWindowTheme(_body.Handle, _theme.Dark && !_theme.Contrast ? "DarkMode_Explorer" : "Explorer", null);
        }

        private static IEnumerable<Control> Inside(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var inner in Inside(child)) yield return inner;
            }
        }

        /// <summary>Names a control across rebuilds: its row, and which of that name it is.</summary>
        private string FocusKey(Control control)
        {
            if (control == null || control.AccessibleName == null) return null;
            // The bar has one stop: the chosen part. Focusing another would choose it.
            if (control is Segment) return ((Segment)control).Checked ? "Appearance" : null;
            var name = control.AccessibleName.Split(':')[0];
            var same = Inside(_body).Where(c => c.AccessibleName != null && c.AccessibleName.Split(':')[0] == name).ToList();
            return name + "#" + same.IndexOf(control);
        }

        /// <summary>Tall enough for what is shown now, standing on the same bottom edge.</summary>
        private void FitHeight()
        {
            var area = Screen.FromControl(this).WorkingArea;
            int height = Math.Min(_y + S(2), area.Height - S(16));
            if (height != Height) SetBounds(Left, area.Bottom - height - S(8), Width, height);
        }

        private Label AddLabel(string text, Font font, Color colour, int x, int width, Color back)
        {
            var label = new Label { Text = text, Font = font, ForeColor = colour, BackColor = back, AutoSize = true, MaximumSize = new Size(S(width), 0), Location = new System.Drawing.Point(S(x), _y), UseMnemonic = false };
            _body.Controls.Add(label);
            return label;
        }

        private int _cardTop;

        private void Section(string title)
        {
            _y += S(10);
            var head = AddLabel(title.ToUpperInvariant(), Px(11, FontStyle.Bold), _theme.Faint, 16, 300, _theme.Back);
            _y += head.PreferredHeight + S(4);
            _cardTop = _y;
            _y += S(10);
            _icons.Clear();
        }

        private void EndSection()
        {
            _y += S(4);
            var card = new Card(_theme, _scale, _icons.Select(i => new KeyValuePair<int, string>(i.Key - _cardTop, i.Value)).ToList())
                { Bounds = new Rectangle(S(12), _cardTop, S(332), _y - _cardTop) };
            _body.Controls.Add(card);
            card.SendToBack();
        }

        /// <summary>A glyph from Windows' icon font beside the row that starts here.</summary>
        private void RowIcon(string glyph) { _icons.Add(new KeyValuePair<int, string>(_y - S(1), glyph)); }

        private void Note(string text)
        {
            var label = AddLabel(text, Px(12), _theme.Faint, 22, 312, _theme.Card);
            _y += label.PreferredHeight + S(8);
        }

        private void SwitchRow(string icon, string title, string caption, bool on, Action<bool> set)
        {
            RowIcon(icon);
            var label = AddLabel(title, Px(14), _theme.Text, 54, 230, _theme.Card);
            var box = new Switch
            {
                Checked = on, Text = title, AccessibleName = title, BackColor = _theme.Card, Theme = _theme,
                Bounds = new Rectangle(S(292), _y, S(40), S(20)),
            };
            box.CheckedChanged += (s, e) => Deferred(() => set(box.Checked));
            _body.Controls.Add(box);
            _y += Math.Max(label.PreferredHeight, S(20)) + S(2);
            if (caption != null)
            {
                var note = AddLabel(caption, Px(12), _theme.Faint, 54, 230, _theme.Card);
                _y += note.PreferredHeight;
            }
            _y += S(10);
        }

        /// <summary>Saving rebuilds the panel, which must wait until the control's own event has finished.</summary>
        private void Deferred(Action action) { BeginInvoke(action); }

        private void Change(Action<Settings> edit) { _controller.Change(edit); }

        private Button NewButton(string text, int x, int width, Color behind)
        {
            var button = new RoundButton(_theme, (float)(4 * _scale))
            {
                Text = text, AccessibleName = text, Font = Px(13), ForeColor = _theme.Text, BackColor = behind,
                Bounds = new Rectangle(S(x), _y, S(width), S(30)), UseMnemonic = false,
            };
            _body.Controls.Add(button);
            return button;
        }

        private void PickRow<T>(string icon, string title, IList<T> values, Func<T, string> name, T current, Action<T> set, string says = null)
        {
            RowIcon(icon);
            var label = AddLabel(title, Px(14), _theme.Text, 54, 115, _theme.Card);
            var combo = new Drop(_theme, (float)(4 * _scale))
            {
                Font = Px(12), AccessibleName = says ?? title, Behind = _theme.Card,
                Bounds = new Rectangle(S(174), _y - S(2), S(158), S(28)),
            };
            foreach (var value in values) combo.Items.Add(name(value));
            combo.SelectedIndex = values.IndexOf(current);
            combo.SelectionChangeCommitted += (s, e) => { var chosen = values[combo.SelectedIndex]; Deferred(() => set(chosen)); };
            _body.Controls.Add(combo);
            _y += Math.Max(label.PreferredHeight, combo.Height) + S(8);
        }

        private void ShortcutRow(string icon, string title, ShortcutSlot slot, KeyCombo combo, KeyCombo fallback, Action<Settings> reset)
        {
            RowIcon(icon);
            var label = AddLabel(title, Px(14), _theme.Text, 54, 90, _theme.Card);
            if (!combo.Equals(fallback))
            {
                var back = NewButton("\u21BA", 140, 30, _theme.Card);
                back.AccessibleName = "Reset " + title;
                back.Click += (s, e) => Deferred(() => Change(reset));
            }
            bool recording = _controller.Router.Recording == slot;
            var button = NewButton(recording ? "Press keys (Esc cancels)" : combo.Display, 174, 158, _theme.Card);
            button.AccessibleName = title + ": " + button.Text;
            _tips.SetToolTip(button, button.Text);
            button.Click += (s, e) => Deferred(() =>
            {
                _controller.Record(recording ? (ShortcutSlot?)null : slot);
                Rebuild();
            });
            _y += Math.Max(label.PreferredHeight, S(30)) + S(8);
            if (recording) Note(_controller.Router.RecordingHint ?? (slot == ShortcutSlot.ScrollUp || slot == ShortcutSlot.ScrollDown ? "Hold Ctrl, Alt or Win, press one key, then let go."
                : "Hold the modifiers, press up to 3 keys together, then let go."));
        }

        /// <summary>The Mac's segmented control: System, Light, Dark across the top.</summary>
        private void AppearanceBar(AppearanceMode current)
        {
            var modes = All<AppearanceMode>();
            int width = 332 / modes.Length;
            var track = new Card(_theme, _scale, new List<KeyValuePair<int, string>>()) { Bounds = new Rectangle(S(12), _y, S(332), S(32)) };
            for (int i = 0; i < modes.Length; i++)
            {
                var mode = modes[i];
                var segment = new Segment(_theme)
                {
                    Text = mode.ToString(), AccessibleName = "Appearance " + mode, Font = Px(13), BackColor = _theme.Card,
                    Checked = mode == current, Bounds = new Rectangle(S(i * width + 3), S(3), S(width - 5), S(26)), UseMnemonic = false,
                };
                segment.CheckedChanged += (s, e) => { if (segment.Checked) Deferred(() => Change(x => x.Appearance = mode)); };
                // Inside the bar, so arrow keys move within it and never from another control into it.
                track.Controls.Add(segment);
            }
            _body.Controls.Add(track);
            _y += S(32);
        }

        private void SpeedRow()
        {
            var current = _controller.Settings.ScrollSpeed;
            var values = Speeds.Select(p => p.Item2).ToList();
            if (!values.Contains(current)) values.Add(current);
            PickRow("\uEC4A", "Speed", values, v => Speeds.Where(p => p.Item2 == v).Select(p => p.Item1).FirstOrDefault() ?? "Custom (" + v + ")", current,
                v => Change(s => s.ScrollSpeed = v));
        }

        private static T[] All<T>() { return (T[])Enum.GetValues(typeof(T)); }

        private void Build()
        {
            var settings = _controller.Settings;
            var defaults = new Settings();
            _y = S(14);
            _body.Controls.Add(new PictureBox { Image = Logo, SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(S(16), _y, S(38), S(38)) });
            var title = AddLabel("HacKey", Px(20, FontStyle.Bold), _theme.Text, 62, 260, _theme.Back);
            _y += title.PreferredHeight;
            var sub = AddLabel("Click and scroll with the keyboard", Px(12), _theme.Faint, 63, 260, _theme.Back);
            _y += sub.PreferredHeight + S(14);
            AppearanceBar(settings.Appearance);

            Section("Click mode");
            ShortcutRow("\uE7C9", "Shortcut", ShortcutSlot.Click, settings.ClickPrimary, defaults.ClickPrimary, s => { s.ClickPrimary = defaults.ClickPrimary; s.ClickSecondary = defaults.ClickSecondary; });
            SwitchRow("\uE765", "Use Alt key for HacKey", "Press Alt by itself to show the letters. Press it again to hide them.", settings.OptionTapClick, on => Change(s => s.OptionTapClick = on));
            SwitchRow("\uE721", "Search by name", "Type a name to jump to it. Off: only the letter labels work.", !settings.LabelsOnlyMode, on => Change(s => s.LabelsOnlyMode = !on));
            SwitchRow("\uE751", "Press Enter to click", "Off: HacKey clicks by itself when one match is left and you stop typing. Shift+Enter always right-clicks.", settings.ReturnToClick, on => Change(s => s.ReturnToClick = on));
            SwitchRow("\uE8EE", "Continuous mode", "Stay in Click mode after each click or app switch, until Esc.", settings.ContinuousMode, on => Change(s => s.ContinuousMode = on));
            EndSection();

            // Hidden unless switched on in settings.json (scrollModeEnabled).
            if (settings.ScrollModeEnabled)
            {
                Section("Scroll mode");
                ShortcutRow("\uE8CB", "Shortcut", ShortcutSlot.Scroll, settings.Scroll, defaults.Scroll, s => s.Scroll = defaults.Scroll);
                PickRow("\uE765", "Scroll keys", All<KeySet>(), k => k.Title(), settings.ScrollKeys, v => Change(s => s.ScrollKeys = v));
                SpeedRow();
                Note("Arrow keys always scroll. Hold Shift to go ten times faster.");
                EndSection();
            }

            Section("Scrolling");
            SwitchRow("\uE8CB", "Scroll while typing", null, settings.TypingScrollEnabled, on => Change(s => s.TypingScrollEnabled = on));
            if (settings.TypingScrollEnabled)
            {
                if (!settings.ScrollModeEnabled) SpeedRow();
                PickRow("\uE765", "Hold", All<ScrollHold>(), h => h.Title(), settings.TypingScrollHold, v => Change(s => s.TypingScrollHold = v), says: "Hold to scroll");
                if (settings.TypingScrollHold == ScrollHold.Custom)
                {
                    ShortcutRow("\uE74A", "Scroll up", ShortcutSlot.ScrollUp, settings.TypingScrollUp, defaults.TypingScrollUp, s => s.TypingScrollUp = defaults.TypingScrollUp);
                    ShortcutRow("\uE74B", "Scroll down", ShortcutSlot.ScrollDown, settings.TypingScrollDown, defaults.TypingScrollDown, s => s.TypingScrollDown = defaults.TypingScrollDown);
                    Note("These scroll under the pointer. Other apps no longer get them.");
                }
                else
                {
                    PickRow("\uE8D2", "Press", All<KeySet>(), k => k.Title(), settings.TypingScrollKeys, v => Change(s => s.TypingScrollKeys = v), says: "Keys that scroll");
                    var faster = (settings.TypingScrollHold.Modifiers() & Mods.Shift) != 0 ? "" : " Add Shift to go faster.";
                    Note("Hold " + settings.TypingScrollHold.Title() + " and press " + Upper(settings.TypingScrollKeys.Letters()) + " to scroll up, left, down, right under the pointer." + faster + " Other apps no longer get these keys.");
                }
            }
            EndSection();

            Section("Arrow keys while typing");
            SwitchRow("\uE8AB", "Use letters as arrow keys", null, settings.ArrowLayerEnabled, on => Change(s => s.ArrowLayerEnabled = on));
            if (settings.ArrowLayerEnabled)
            {
                PickRow("\uE765", "Hold", All<ArrowHold>(), h => h.ToString(), settings.ArrowHold, v => Change(s => s.ArrowHold = v), says: "Hold for arrows");
                PickRow("\uE8D2", "Press", All<KeySet>(), k => k.Title(), settings.ArrowKeys, v => Change(s => s.ArrowKeys = v), says: "Arrow keys");
                var hold = settings.ArrowHold.ToString();
                var note = "Hold " + hold + " and press " + Upper(settings.ArrowKeys.Letters()) + " for up, left, down, right. Add Shift to select text.";
                if (settings.ArrowHold != ArrowHold.Ctrl) note += " Add Ctrl to jump to the start or end.";
                note += " This replaces " + string.Join(", ", settings.ArrowKeys.Letters().Select(l => hold + "+" + l.ToUpperInvariant())) + " in other apps.";
                Note(note);
                var click = settings.ClickPrimary;
                if (click.Extra.Length == 0 && (click.Modifiers & settings.ArrowHold.Modifier()) != 0
                    && settings.ArrowKeys.Letters().Any(l => char.ToUpperInvariant(l[0]) == click.Code))
                    Note(click.Display + " opens Click mode, so it is not an arrow.");
                // Windows locks the PC on Win+L before any program sees it.
                if (settings.ArrowHold == ArrowHold.Win && settings.ArrowKeys.Letters().Contains("l"))
                    Note("Windows keeps Win+L for locking the PC, so L cannot be an arrow with Win. Pick W A S D or another Hold.");
                var taken = settings.ArrowKeysTakenByScroll;
                if (taken.Length > 0) Note("Scroll while typing also uses " + Upper(taken) + ", so those combinations scroll instead. Pick another Hold there to keep both.");
            }
            SwitchRow("\uE752", "Caps Lock works as Alt", "Alt under your left little finger. Normal again when you turn this off or quit HacKey.", settings.CapsLockAsOption, on => Change(s => { s.CapsLockAsOption = on; if (on) s.CapsLockTogglesArrows = false; }));
            SwitchRow("\uE72C", "Caps Lock turns arrow keys on and off", "Press Caps Lock to switch the letter arrow keys on or off. It no longer types capitals.", settings.CapsLockTogglesArrows, on => Change(s => { s.CapsLockTogglesArrows = on; if (on) s.CapsLockAsOption = false; }));
            EndSection();

            Section("General");
            PickRow("\uE8E9", "Label size", All<LabelSize>(), l => l.ToString(), settings.LabelSize, v => Change(s => s.LabelSize = v));
            SwitchRow("\uE7E8", "Open at login", null, Windows10.OpensAtLogin, SetLogin);
            SwitchRow("\uE7EF", "Run as administrator", "To click in windows that run as administrator. Windows asks you to confirm. At sign-in HacKey starts without it: quit and open it again.", settings.RunAsAdmin, SetAdmin);
            var app = _controller.LastApp;
            if (app != null)
                SwitchRow("\uE733", "Turn off in " + app, null, settings.IgnoredApps.Contains(app), on => Change(s => { if (on) s.IgnoredApps.Add(app); else s.IgnoredApps.Remove(app); }));
            EndSection();

            _y += S(10);
            var status = AddLabel(Windows10.Elevated ? "Running as administrator. No other permission is needed."
                : "Ready. No permission is needed.", Px(12), _theme.Faint, 16, 320, _theme.Back);
            _y += status.PreferredHeight + S(8);
            if (!Installer.RunningInstalled)
            {
                var install = NewButton("Install on this PC", 12, 332, _theme.Back);
                install.Click += (s, e) => Deferred(Install);
                _y += S(36);
            }
            var version = AddLabel("Version " + Program.Version, Px(12), _theme.Faint, 16, 150, _theme.Back);
            var update = NewButton("Check for Updates", 182, 162, _theme.Back);
            update.Click += (s, e) => Deferred(() => { HidePanel("checking for updates"); CheckForUpdates(); });
            _y += S(36);
            var restore = NewButton("Restore defaults", 12, 162, _theme.Back);
            restore.Click += (s, e) => Deferred(() => Change(x =>
            {
                var fresh = new Settings { WelcomeShown = true, RunAsAdmin = x.RunAsAdmin };
                foreach (var ignored in x.IgnoredApps) fresh.IgnoredApps.Add(ignored);
                CopyInto(fresh, x);
            }));
            var quit = NewButton("Quit HacKey", 182, 162, _theme.Back);
            quit.Click += (s, e) => Quit();
            _y += S(40);
        }

        private static string Upper(IEnumerable<string> letters) { return string.Join(" ", letters.Select(l => l.ToUpperInvariant())); }

        private static void CopyInto(Settings from, Settings to)
        {
            foreach (var field in typeof(Settings).GetFields()) field.SetValue(to, field.GetValue(from));
        }

        private void Install()
        {
            var problem = Installer.Install();
            if (problem == null)
            {
                System.Diagnostics.Process.Start(Installer.Target, "--restart");
                Quit();
                return;
            }
            _prompting = true;
            MessageBox.Show(this, problem, "HacKey could not be installed");
            _prompting = false;
        }

        private void SetLogin(bool on)
        {
            var problem = Windows10.SetOpensAtLogin(on);
            if (problem != null)
            {
                _prompting = true;
                // Never let the switch just flip back without saying why.
                MessageBox.Show(this, problem + "\n\nRunning from: " + Application.ExecutablePath,
                    on ? "HacKey could not be set to open at login" : "HacKey could not be removed from startup");
                _prompting = false;
            }
            Rebuild();
        }

        private void SetAdmin(bool on)
        {
            Change(s => s.RunAsAdmin = on);
            RestartForAdmin();
        }
    }
}
