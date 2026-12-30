using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using HacKey.Core;

namespace HacKey
{
    /// <summary>An on/off switch that is still a check box to screen readers and keyboards.</summary>
    internal sealed class Switch : CheckBox
    {
        public Color Track, Accent;

        public Switch() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var path = new GraphicsPath())
            {
                path.AddArc(r.X, r.Y, r.Height, r.Height, 90, 180);
                path.AddArc(r.Right - r.Height, r.Y, r.Height, r.Height, 270, 180);
                path.CloseFigure();
                using (var brush = new SolidBrush(Checked ? Accent : Track)) g.FillPath(brush, path);
                if (Focused && ShowFocusCues) using (var pen = new Pen(ForeColor, 1)) g.DrawPath(pen, path);
            }
            float knob = r.Height - 4;
            g.FillEllipse(Brushes.White, Checked ? r.Right - knob - 2 : r.X + 2, r.Y + 2, knob, knob);
        }
    }

    /// <summary>The panel opened from the notification-area icon.</summary>
    internal sealed class Panel : Form
    {
        private readonly Controller _controller;
        public Action CheckForUpdates, Quit, RestartForAdmin;
        private double _scale = 1;
        private bool _dark, _prompting;
        private Color _back, _card, _text, _faint, _accent;
        private readonly System.Windows.Forms.Panel _body = new System.Windows.Forms.Panel { AutoScroll = true, Dock = DockStyle.Fill };
        private int _y;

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

        private int S(int value) { return (int)Math.Round(value * _scale); }

        public void Toggle()
        {
            if (Visible) { HidePanel("toggled"); return; }
            var cursor = Cursor.Position;
            var area = Screen.FromPoint(cursor).WorkingArea;
            _scale = Native.ScaleAt(cursor.X, cursor.Y);
            // "Show desktop" and friends can leave it minimised, where new bounds are ignored.
            WindowState = FormWindowState.Normal;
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
            _controller.Router.StartRecording(null);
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
            if (e.KeyCode == Keys.Escape) HidePanel("Esc");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel("closed"); }
            base.OnFormClosing(e);
        }

        private Font Px(float size, FontStyle style = FontStyle.Regular) { return new Font("Segoe UI", (float)(size * _scale), style, GraphicsUnit.Pixel); }

        private void Colours()
        {
            var appearance = _controller.Settings.Appearance;
            _dark = appearance == AppearanceMode.Dark || appearance == AppearanceMode.System && Windows10.DarkTheme;
            _back = _dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
            _card = _dark ? Color.FromArgb(45, 45, 45) : Color.White;
            _text = _dark ? Color.White : Color.FromArgb(26, 26, 26);
            _faint = _dark ? Color.FromArgb(190, 190, 190) : Color.FromArgb(75, 75, 75);
            _accent = Color.FromArgb(0, 103, 192);
            if (SystemInformation.HighContrast)
            {
                _back = _card = SystemColors.Window;
                _text = _faint = SystemColors.WindowText;
                _accent = SystemColors.Highlight;
            }
        }

        public void Rebuild()
        {
            Colours();
            var scroll = _body.AutoScrollPosition;
            SuspendLayout();
            _body.SuspendLayout();
            foreach (var old in _body.Controls.Cast<Control>().ToList()) { _body.Controls.Remove(old); old.Dispose(); }
            _body.AutoScrollPosition = System.Drawing.Point.Empty;
            BackColor = _back;
            _body.BackColor = _back;
            Build();
            _body.ResumeLayout();
            ResumeLayout();
            _body.AutoScrollPosition = new System.Drawing.Point(0, -scroll.Y);
            // Or a dark panel gets a white scroll bar.
            Native.SetWindowTheme(_body.Handle, _dark && !SystemInformation.HighContrast ? "DarkMode_Explorer" : "Explorer", null);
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
            var head = AddLabel(title.ToUpperInvariant(), Px(11, FontStyle.Bold), _faint, 20, 300, _back);
            _y += head.PreferredHeight + S(4);
            _cardTop = _y;
            _y += S(8);
        }

        private void EndSection()
        {
            _y += S(6);
            var card = new System.Windows.Forms.Panel { BackColor = _card, Bounds = new Rectangle(S(12), _cardTop, S(332), _y - _cardTop) };
            _body.Controls.Add(card);
            card.SendToBack();
        }

        private void Note(string text)
        {
            var label = AddLabel(text, Px(12), _faint, 24, 304, _card);
            _y += label.PreferredHeight + S(6);
        }

        private void SwitchRow(string title, string caption, bool on, Action<bool> set)
        {
            var label = AddLabel(title, Px(14), _text, 24, 250, _card);
            var box = new Switch
            {
                Checked = on, Text = title, AccessibleName = title, BackColor = _card, ForeColor = _text,
                Track = _dark ? Color.FromArgb(110, 110, 110) : Color.FromArgb(160, 160, 160), Accent = _accent,
                Bounds = new Rectangle(S(292), _y, S(40), S(20)),
            };
            box.CheckedChanged += (s, e) => Deferred(() => set(box.Checked));
            _body.Controls.Add(box);
            _y += Math.Max(label.PreferredHeight, S(20)) + S(2);
            if (caption != null)
            {
                var note = AddLabel(caption, Px(12), _faint, 24, 258, _card);
                _y += note.PreferredHeight;
            }
            _y += S(8);
        }

        /// <summary>Saving rebuilds the panel, which must wait until the control's own event has finished.</summary>
        private void Deferred(Action action) { BeginInvoke(action); }

        private void Change(Action<Settings> edit) { _controller.Change(edit); }

        private Button NewButton(string text, int x, int width, Color back)
        {
            var button = new Button
            {
                Text = text, Font = Px(13), ForeColor = _text, BackColor = _dark ? Color.FromArgb(62, 62, 62) : Color.FromArgb(232, 232, 232),
                FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(S(x), _y, S(width), S(28)), UseMnemonic = false,
            };
            button.FlatAppearance.BorderSize = 0;
            if (SystemInformation.HighContrast)
            {
                button.BackColor = SystemColors.Window;
                button.ForeColor = SystemColors.WindowText;
                button.FlatAppearance.BorderSize = 1;
            }
            _body.Controls.Add(button);
            return button;
        }

        private void PickRow<T>(string title, IList<T> values, Func<T, string> name, T current, Action<T> set, Color? behind = null, string says = null)
        {
            var label = AddLabel(title, Px(14), _text, 24, 150, behind ?? _card);
            var combo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Font = Px(13), AccessibleName = says ?? title, FlatStyle = FlatStyle.Flat,
                BackColor = SystemInformation.HighContrast ? SystemColors.Window : _dark ? Color.FromArgb(62, 62, 62) : Color.White, ForeColor = _text,
                Bounds = new Rectangle(S(174), _y - S(2), S(158), S(26)),
            };
            foreach (var value in values) combo.Items.Add(name(value));
            combo.SelectedIndex = values.IndexOf(current);
            combo.SelectionChangeCommitted += (s, e) => { var chosen = values[combo.SelectedIndex]; Deferred(() => set(chosen)); };
            _body.Controls.Add(combo);
            _y += Math.Max(label.PreferredHeight, combo.Height) + S(8);
        }

        private void ShortcutRow(string title, ShortcutSlot slot, KeyCombo combo, KeyCombo fallback, Action<Settings> reset)
        {
            var label = AddLabel(title, Px(14), _text, 24, 120, _card);
            if (!combo.Equals(fallback))
            {
                var back = NewButton("\u21BA", 140, 30, _card);
                back.AccessibleName = "Reset " + title;
                back.Click += (s, e) => Deferred(() => Change(reset));
            }
            bool recording = _controller.Router.Recording == slot;
            var button = NewButton(recording ? "Press keys (Esc cancels)" : combo.Display, 174, 158, _card);
            button.AccessibleName = title + ": " + button.Text;
            button.Click += (s, e) => Deferred(() =>
            {
                _controller.Router.StartRecording(recording ? (ShortcutSlot?)null : slot);
                Rebuild();
            });
            _y += Math.Max(label.PreferredHeight, S(28)) + S(8);
            if (recording) Note(_controller.Router.RecordingHint ?? (slot == ShortcutSlot.ScrollUp || slot == ShortcutSlot.ScrollDown ? "Hold Ctrl, Alt or Win, press one key, then let go."
                : "Hold the modifiers, press up to 3 keys together, then let go."));
        }

        private void SpeedRow()
        {
            var current = _controller.Settings.ScrollSpeed;
            var values = Speeds.Select(p => p.Item2).ToList();
            if (!values.Contains(current)) values.Add(current);
            PickRow("Speed", values, v => Speeds.Where(p => p.Item2 == v).Select(p => p.Item1).FirstOrDefault() ?? "Custom (" + v + ")", current,
                v => Change(s => s.ScrollSpeed = v));
        }

        private static T[] All<T>() { return (T[])Enum.GetValues(typeof(T)); }

        private void Build()
        {
            var settings = _controller.Settings;
            var defaults = new Settings();
            _y = S(14);
            var title = AddLabel("HacKey", Px(20, FontStyle.Bold), _text, 20, 300, _back);
            _y += title.PreferredHeight;
            var sub = AddLabel("Click and scroll with the keyboard", Px(12), _faint, 20, 300, _back);
            _y += sub.PreferredHeight + S(10);
            PickRow("Appearance", All<AppearanceMode>(), a => a.ToString(), settings.Appearance, v => Change(s => s.Appearance = v), _back);

            Section("Click mode");
            ShortcutRow("Shortcut", ShortcutSlot.Click, settings.ClickPrimary, defaults.ClickPrimary, s => { s.ClickPrimary = defaults.ClickPrimary; s.ClickSecondary = defaults.ClickSecondary; });
            SwitchRow("Use Alt key for HacKey", "Press Alt by itself to show the letters. Press it again to hide them.", settings.OptionTapClick, on => Change(s => s.OptionTapClick = on));
            SwitchRow("Search by name", "Type a name to jump to it. Off: only the letter labels work.", !settings.LabelsOnlyMode, on => Change(s => s.LabelsOnlyMode = !on));
            SwitchRow("Press Enter to click", "Off: HacKey clicks by itself when one match is left and you stop typing. Shift+Enter always right-clicks.", settings.ReturnToClick, on => Change(s => s.ReturnToClick = on));
            SwitchRow("Continuous mode", "Stay in Click mode after each click or app switch, until Esc.", settings.ContinuousMode, on => Change(s => s.ContinuousMode = on));
            EndSection();

            // Hidden unless switched on in settings.json (scrollModeEnabled).
            if (settings.ScrollModeEnabled)
            {
                Section("Scroll mode");
                ShortcutRow("Shortcut", ShortcutSlot.Scroll, settings.Scroll, defaults.Scroll, s => s.Scroll = defaults.Scroll);
                PickRow("Scroll keys", All<KeySet>(), k => k.Title(), settings.ScrollKeys, v => Change(s => s.ScrollKeys = v));
                SpeedRow();
                Note("Arrow keys always scroll. Hold Shift to go ten times faster.");
                EndSection();
            }

            Section("Scrolling");
            SwitchRow("Scroll while typing", null, settings.TypingScrollEnabled, on => Change(s => s.TypingScrollEnabled = on));
            if (settings.TypingScrollEnabled)
            {
                if (!settings.ScrollModeEnabled) SpeedRow();
                PickRow("Hold", All<ScrollHold>(), h => h.Title(), settings.TypingScrollHold, v => Change(s => s.TypingScrollHold = v), says: "Hold to scroll");
                if (settings.TypingScrollHold == ScrollHold.Custom)
                {
                    ShortcutRow("Scroll up", ShortcutSlot.ScrollUp, settings.TypingScrollUp, defaults.TypingScrollUp, s => s.TypingScrollUp = defaults.TypingScrollUp);
                    ShortcutRow("Scroll down", ShortcutSlot.ScrollDown, settings.TypingScrollDown, defaults.TypingScrollDown, s => s.TypingScrollDown = defaults.TypingScrollDown);
                    Note("These scroll under the pointer. Other apps no longer get them.");
                }
                else
                {
                    PickRow("Press", All<KeySet>(), k => k.Title(), settings.TypingScrollKeys, v => Change(s => s.TypingScrollKeys = v), says: "Keys that scroll");
                    var faster = (settings.TypingScrollHold.Modifiers() & Mods.Shift) != 0 ? "" : " Add Shift to go faster.";
                    Note("Hold " + settings.TypingScrollHold.Title() + " and press " + Upper(settings.TypingScrollKeys.Letters()) + " to scroll up, left, down, right under the pointer." + faster + " Other apps no longer get these keys.");
                }
            }
            EndSection();

            Section("Arrow keys while typing");
            SwitchRow("Use letters as arrow keys", null, settings.ArrowLayerEnabled, on => Change(s => s.ArrowLayerEnabled = on));
            if (settings.ArrowLayerEnabled)
            {
                PickRow("Hold", All<ArrowHold>(), h => h.ToString(), settings.ArrowHold, v => Change(s => s.ArrowHold = v), says: "Hold for arrows");
                PickRow("Press", All<KeySet>(), k => k.Title(), settings.ArrowKeys, v => Change(s => s.ArrowKeys = v), says: "Arrow keys");
                var hold = settings.ArrowHold.ToString();
                var note = "Hold " + hold + " and press " + Upper(settings.ArrowKeys.Letters()) + " for up, left, down, right. Add Shift to select text.";
                if (settings.ArrowHold != ArrowHold.Ctrl) note += " Add Ctrl to jump to the start or end.";
                note += " This replaces " + string.Join(", ", settings.ArrowKeys.Letters().Select(l => hold + "+" + l.ToUpperInvariant())) + " in other apps.";
                Note(note);
                // Windows locks the PC on Win+L before any program sees it.
                if (settings.ArrowHold == ArrowHold.Win && settings.ArrowKeys.Letters().Contains("l"))
                    Note("Windows keeps Win+L for locking the PC, so L cannot be an arrow with Win. Pick W A S D or another Hold.");
                var taken = settings.ArrowKeysTakenByScroll;
                if (taken.Length > 0) Note("Scroll while typing also uses " + Upper(taken) + ", so those combinations scroll instead. Pick another Hold there to keep both.");
            }
            SwitchRow("Caps Lock works as Alt", "Alt under your left little finger. Normal again when you turn this off or quit HacKey.", settings.CapsLockAsOption, on => Change(s => { s.CapsLockAsOption = on; if (on) s.CapsLockTogglesArrows = false; }));
            SwitchRow("Caps Lock turns arrow keys on and off", "Press Caps Lock to switch the letter arrow keys on or off. It no longer types capitals.", settings.CapsLockTogglesArrows, on => Change(s => { s.CapsLockTogglesArrows = on; if (on) s.CapsLockAsOption = false; }));
            EndSection();

            Section("General");
            PickRow("Label size", All<LabelSize>(), l => l.ToString(), settings.LabelSize, v => Change(s => s.LabelSize = v));
            SwitchRow("Open at login", null, Windows10.OpensAtLogin, SetLogin);
            SwitchRow("Run as administrator", "Needed to click in windows that run as administrator. Windows asks you to confirm.", settings.RunAsAdmin, SetAdmin);
            var app = _controller.LastApp;
            if (app != null)
                SwitchRow("Turn off in " + app, null, settings.IgnoredApps.Contains(app), on => Change(s => { if (on) s.IgnoredApps.Add(app); else s.IgnoredApps.Remove(app); }));
            EndSection();

            _y += S(10);
            var status = AddLabel(Windows10.Elevated ? "Running as administrator. No other permission is needed."
                : "Ready. No permission is needed.", Px(12), _faint, 20, 310, _back);
            _y += status.PreferredHeight + S(8);
            if (!Installer.RunningInstalled)
            {
                var install = NewButton("Install on this PC", 12, 332, _back);
                install.Click += (s, e) => Deferred(Install);
                _y += S(36);
            }
            var version = AddLabel("Version " + Program.Version, Px(12), _faint, 20, 140, _back);
            var update = NewButton("Check for Updates", 182, 162, _back);
            update.Click += (s, e) => Deferred(() => { HidePanel("checking for updates"); CheckForUpdates(); });
            _y += S(36);
            var restore = NewButton("Restore defaults", 12, 162, _back);
            restore.Click += (s, e) => Deferred(() => Change(x =>
            {
                var fresh = new Settings { WelcomeShown = true, RunAsAdmin = x.RunAsAdmin };
                foreach (var ignored in x.IgnoredApps) fresh.IgnoredApps.Add(ignored);
                CopyInto(fresh, x);
            }));
            var quit = NewButton("Quit HacKey", 182, 162, _back);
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
            var problem = Windows10.SetOpensAtLogin(on, _controller.Settings.RunAsAdmin);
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
            bool atLogin = Windows10.OpensAtLogin;
            Change(s => s.RunAsAdmin = on);
            // What starts at login has to start the way it is now wanted.
            if (atLogin) SetLogin(true);
            RestartForAdmin();
        }
    }
}
