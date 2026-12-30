using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using HacKey.Core;

namespace HacKey.E2E
{
    /// <summary>
    /// Every change a person can make, made in the panel of one running HacKey, then tried at once:
    /// nothing is restarted and the settings file is never written by the test.
    /// </summary>
    internal static partial class Program
    {
        private static bool PanelOpen { get { var w = Sys.FindWindow(null, "HacKey"); return w != IntPtr.Zero && Sys.IsWindowVisible(w); } }

        private static void ClosePanel()
        {
            Sys.Press(Esc);
            WaitFor(() => !PanelOpen, 5000, "Esc did not close the panel");
        }

        /// <summary>Opens the panel, makes the change, closes it and brings the fixture back.</summary>
        private static void InPanel(Action change)
        {
            OpenPanel();
            change();
            ClosePanel();
            Fresh();
        }

        private static void Flip(string name, Func<Settings, bool> value, bool wanted)
        {
            if (value(Saved()) == wanted) return;
            Use(name);
            WaitFor(() => value(Saved()) == wanted, 4000, "'" + name + "' was not saved as " + wanted);
            Thread.Sleep(400);
        }

        /// <summary>Chooses from a drop-down with the arrow keys, as a person would.</summary>
        private static void Pick(string name, Func<Settings, int> current, int wanted)
        {
            for (int step = 0; step < 12 && current(Saved()) != wanted; step++)
            {
                int before = current(Saved());
                PanelElement(name).SetFocus();
                Thread.Sleep(300);
                Sys.Press(before < wanted ? Vk.Down : Vk.Up);
                WaitFor(() => current(Saved()) != before, 4000, "'" + name + "' did not change from choice " + before);
                Thread.Sleep(500);
            }
            Expect(current(Saved()) == wanted, "'" + name + "' is at choice " + current(Saved()) + ", not " + wanted);
        }

        private static void Record(string button, params int[] keys)
        {
            Use(button);
            Sys.Press(keys);
            Thread.Sleep(900);
        }

        private static int Scrolled(params int[] keys)
        {
            _fixture.Do(() => { _fixture.Long.Select(0, 0); _fixture.Long.ScrollToCaret(); });
            Point(_fixture.Long);
            Thread.Sleep(200);
            Sys.Press(keys);
            Thread.Sleep(700);
            return _fixture.TopLine;
        }

        private static void Words(string text, int caret)
        {
            _fixture.Do(() => { _fixture.Notes.Text = text; _fixture.Notes.Focus(); _fixture.Notes.Select(caret, 0); });
            Thread.Sleep(200);
        }

        private static int Caret { get { return _fixture.On(() => _fixture.Notes.SelectionStart); } }

        private static string TaskXml()
        {
            var ask = new ProcessStartInfo("schtasks.exe", "/query /tn HacKey /xml") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var process = Process.Start(ask))
            {
                var text = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 ? text : "";
            }
        }

        private static void Labels() { Scanned(() => Sys.Press(Ctrl, Shift, 'K')); }

        private static void ToggleTests()
        {
            Start(s => s.Appearance = AppearanceMode.Light);
            Check("Alt key on, then off again", () =>
            {
                InPanel(() => Flip("Use Alt key for HacKey", s => s.OptionTapClick, true));
                Scanned(() => Sys.Press(Alt));
                Sys.Press(Esc);
                InPanel(() => Flip("Use Alt key for HacKey", s => s.OptionTapClick, false));
                NoScan(() => Sys.Press(Alt));
                Sys.Press(Esc);
            });
            Check("Search by name off, then on again", () =>
            {
                InPanel(() => Flip("Search by name", s => s.LabelsOnlyMode, true));
                Sys.Type(LabelOf(Show(), "Alpha Button"));
                Got("click:Alpha Button");
                InPanel(() => Flip("Search by name", s => s.LabelsOnlyMode, false));
                Labels();
                Choose("bravo");
                Got("click:Bravo Button");
            });
            Check("Press Enter to click off, then on again", () =>
            {
                InPanel(() => Flip("Press Enter to click", s => s.ReturnToClick, false));
                Labels();
                Sys.Type("alpha");
                Got("click:Alpha Button");
                InPanel(() => Flip("Press Enter to click", s => s.ReturnToClick, true));
                Labels();
                Sys.Type("bravo");
                Thread.Sleep(1500);
                Expect(!_fixture.Recorded.Contains("click:Bravo Button"), "clicked without Enter");
                Sys.Press(Enter);
                Got("click:Bravo Button");
            });
            Check("keys typed slowly, with a pause before each, all reach HacKey", () =>
            {
                Labels();
                foreach (var letter in "bravo")
                {
                    Thread.Sleep(1300);
                    Sys.Type(letter.ToString());
                }
                Thread.Sleep(1300);
                Sys.Press(Enter);
                Got("click:Bravo Button");
                Expect(Notes == "", "leaked into the app: '" + Notes + "'");
                Expect(!ReadLog().Contains("reinstalling"), "working hooks were taken for dropped ones");
            });
            Check("Continuous mode on, then off again", () =>
            {
                InPanel(() => Flip("Continuous mode", s => s.ContinuousMode, true));
                Labels();
                Scanned(() => Choose("alpha"));
                Sys.Press(Esc);
                InPanel(() => Flip("Continuous mode", s => s.ContinuousMode, false));
                Labels();
                Choose("bravo");
                Got("click:Bravo Button");
                Thread.Sleep(1200);
                Expect(!LabelsOnScreen, "labels came back");
            });
            Check("each label size and appearance, chosen in the panel", () =>
            {
                foreach (LabelSize size in new[] { LabelSize.Large, LabelSize.Small, LabelSize.Medium })
                {
                    InPanel(() => Pick("Label size", s => (int)s.LabelSize, (int)size));
                    Labels();
                    Shot("set-size-" + size);
                    Sys.Press(Esc);
                }
                foreach (AppearanceMode mode in new[] { AppearanceMode.Dark, AppearanceMode.System, AppearanceMode.Light })
                {
                    OpenPanel();
                    PanelElement("Appearance " + mode).SetFocus();
                    Thread.Sleep(300);
                    // Focus alone usually chooses it; Space does for certain.
                    Sys.Press(Vk.Space);
                    WaitFor(() => Saved().Appearance == mode, 4000, "appearance not saved as " + mode);
                    Shot("set-panel-" + mode);
                    ClosePanel();
                    Fresh();
                }
            });
            Check("Scroll while typing on, each speed, then off", () =>
            {
                InPanel(() => Flip("Scroll while typing", s => s.TypingScrollEnabled, true));
                var speeds = new[] { 60, 120, 240, 480 };
                var lines = new int[speeds.Length];
                for (int i = 0; i < speeds.Length; i++)
                {
                    InPanel(() => Pick("Speed", s => Array.IndexOf(speeds, s.ScrollSpeed), i));
                    lines[i] = Scrolled(Alt, Quote);
                }
                Say("    (lines per press: " + string.Join(", ", lines) + ")");
                Expect(lines.Zip(lines.Skip(1), (a, b) => a <= b).All(x => x) && lines[3] > lines[0] && lines[1] > 0, "speeds: " + string.Join(", ", lines));
                // Held down, the key repeats while HacKey has Alt lifted for the wheel: it must go on scrolling.
                _fixture.Do(() => { _fixture.Long.Select(0, 0); _fixture.Long.ScrollToCaret(); });
                Point(_fixture.Long);
                Sys.Down(Alt);
                for (int i = 0; i < 20; i++) Sys.Down(Quote);
                Sys.Up(Quote);
                Thread.Sleep(1500);
                int held = _fixture.TopLine;
                Sys.Press(Quote);
                Sys.Press(Quote);
                Thread.Sleep(700);
                int again = _fixture.TopLine;
                Sys.Up(Alt);
                Thread.Sleep(300);
                Expect(held > 0 && again > held && Notes == "", "held: " + held + " then " + again + " lines, typed '" + Notes + "'");
                // Alt still held after a scroll is still Alt for everything else: Alt+F opens the File menu.
                Point(_fixture.Long);
                Sys.Down(Alt);
                Sys.Press(Quote);
                Thread.Sleep(500);
                Sys.Press('F');
                Sys.Up(Alt);
                Thread.Sleep(700);
                bool menu = Sys.InMenuMode;
                Sys.Press(Esc);
                Sys.Press(Esc);
                Expect(menu, "Alt held after a scroll did not reach the next key");
                InPanel(() => Flip("Scroll while typing", s => s.TypingScrollEnabled, false));
                Expect(Scrolled(Alt, Quote) == 0, "still scrolls when off");
            });
            Check("every pair of held keys with every set of letters", () =>
            {
                var holds = new[] { ScrollHold.CtrlAlt, ScrollHold.AltShift, ScrollHold.AltWin, ScrollHold.CtrlWin };
                var codes = new[] { new[] { Ctrl, Alt }, new[] { Alt, Shift }, new[] { Alt, Win }, new[] { Ctrl, Win } };
                InPanel(() => { Flip("Scroll while typing", s => s.TypingScrollEnabled, true); Pick("Speed", s => Array.IndexOf(new[] { 60, 120, 240, 480 }, s.ScrollSpeed), 1); });
                for (int h = 0; h < holds.Length; h++)
                    foreach (KeySet set in Enum.GetValues(typeof(KeySet)))
                    {
                        InPanel(() => { Pick("Hold to scroll", s => (int)s.TypingScrollHold, (int)holds[h]); Pick("Keys that scroll", s => (int)s.TypingScrollKeys, (int)set); });
                        int down = char.ToUpperInvariant(set.Letters()[2][0]);
                        int moved = Scrolled(codes[h][0], codes[h][1], down);
                        Expect(moved > 0, holds[h] + " + " + set + " did not scroll");
                        Expect(Notes == "" && Sys.ForegroundTitle == "HacKey Fixture" && !Sys.InMenuMode, holds[h] + " + " + set + " typed '" + Notes + "' or opened something: " + Sys.ForegroundTitle + ", menu " + Sys.InMenuMode
                            + ", alt " + (Sys.GetAsyncKeyState(Alt) < 0) + ", shift " + (Sys.GetAsyncKeyState(Shift) < 0) + ", win " + (Sys.GetAsyncKeyState(Win) < 0));
                    }
            });
            Check("own scroll keys recorded, a clash refused, reset", () =>
            {
                OpenPanel();
                Pick("Hold to scroll", s => (int)s.TypingScrollHold, (int)ScrollHold.Custom);
                Record("Scroll down: " + new Settings().TypingScrollDown.Display, Ctrl, Shift, 'U');
                Expect(Saved().TypingScrollDown.Code == 'U', "not recorded");
                Record("Scroll up: " + new Settings().TypingScrollUp.Display, Ctrl, Shift, 'K');
                Expect(Saved().TypingScrollUp.Code == Semicolon, "took the click shortcut");
                Shot("set-panel-own-scroll-keys");
                Sys.Press(Esc);
                Thread.Sleep(600);
                if (PanelOpen) ClosePanel();
                Fresh();
                Expect(Scrolled(Ctrl, Shift, 'U') > 0, "the recorded key does not scroll");
                Expect(Scrolled(Alt, Quote) == 0, "the old key still scrolls");
                InPanel(() => { Use("Reset Scroll down"); WaitFor(() => Saved().TypingScrollDown.Code == Quote, 4000, "not reset"); Flip("Scroll while typing", s => s.TypingScrollEnabled, false); });
            });
            Check("arrow letters: every held key and set of letters, then off", () =>
            {
                InPanel(() => Flip("Use letters as arrow keys", s => s.ArrowLayerEnabled, true));
                var holds = new[] { Alt, Ctrl, Win };
                for (int h = 0; h < holds.Length; h++)
                    foreach (KeySet set in Enum.GetValues(typeof(KeySet)))
                    {
                        InPanel(() => { Pick("Hold for arrows", s => (int)s.ArrowHold, h); Pick("Arrow keys", s => (int)s.ArrowKeys, (int)set); });
                        Words("hello", 5);
                        Sys.Press(holds[h], char.ToUpperInvariant(set.Letters()[1][0]));
                        WaitFor(() => Caret == 4, 3000, (ArrowHold)h + " + " + set + ": did not move left, caret " + Caret + ", text '" + Notes + "'");
                        Expect(Notes == "hello" && Sys.ForegroundTitle == "HacKey Fixture" && !Sys.InMenuMode, (ArrowHold)h + " + " + set + " opened something: " + Sys.ForegroundTitle);
                    }
                OpenPanel();
                Pick("Hold for arrows", s => (int)s.ArrowHold, (int)ArrowHold.Win);
                Pick("Arrow keys", s => (int)s.ArrowKeys, (int)KeySet.Ijkl);
                Shot("set-panel-win-arrows");
                Pick("Hold for arrows", s => (int)s.ArrowHold, (int)ArrowHold.Alt);
                Flip("Use letters as arrow keys", s => s.ArrowLayerEnabled, false);
                ClosePanel();
                Fresh();
                Words("hello", 5);
                Sys.Press(Alt, 'J');
                Thread.Sleep(600);
                Expect(Caret == 5, "still an arrow when off");
            });
            Check("the two Caps Lock switches turn each other off, and Caps Lock comes back", () =>
            {
                InPanel(() => Flip("Caps Lock works as Alt", s => s.CapsLockAsOption, true));
                Expect(!Control.IsKeyLocked(Keys.CapsLock), "capitals are on");
                InPanel(() => Flip("Caps Lock turns arrow keys on and off", s => s.CapsLockTogglesArrows, true));
                Expect(!Saved().CapsLockAsOption, "both are on");
                Sys.Press(Caps);
                WaitFor(() => Saved().ArrowLayerEnabled, 3000, "Caps Lock did not switch the arrows on");
                Sys.Press(Caps);
                WaitFor(() => !Saved().ArrowLayerEnabled, 3000, "Caps Lock did not switch the arrows off");
                InPanel(() => Flip("Caps Lock works as Alt", s => s.CapsLockAsOption, true));
                Expect(!Saved().CapsLockTogglesArrows, "both are on");
                InPanel(() => Flip("Caps Lock works as Alt", s => s.CapsLockAsOption, false));
                Sys.Press(Caps);
                Thread.Sleep(400);
                bool on = Control.IsKeyLocked(Keys.CapsLock);
                Sys.Press(Caps);
                Thread.Sleep(400);
                Expect(on && !Control.IsKeyLocked(Keys.CapsLock), "Caps Lock is not back to normal");
            });
            Check("turned off in the app you came from, then on again", () =>
            {
                // The panel names whatever was in front last: the fixture, not a window of the runner's.
                Fresh();
                InPanel(() => Flip("Turn off in hackeye2e", s => s.IgnoredApps.Contains("hackeye2e"), true));
                NoScan(() => Sys.Press(Ctrl, Shift, 'K'));
                InPanel(() => Flip("Turn off in hackeye2e", s => s.IgnoredApps.Contains("hackeye2e"), false));
                Labels();
                Sys.Press(Esc);
            });
            Check("the click shortcut changed to other keys, each tried, then reset", () =>
            {
                var choices = new[] { new[] { Ctrl, Alt, (int)'U' }, new[] { Ctrl, 0x77 }, new[] { Ctrl, Shift, (int)'A', (int)'S' }, new[] { Alt, Shift, (int)'G' } };
                var previous = new[] { Ctrl, Shift, (int)'K' };
                // A second try starts from whatever the first one had recorded.
                if (!Saved().ClickPrimary.Equals(new Settings().ClickPrimary)) InPanel(() => Use("Reset Shortcut"));
                foreach (var keys in choices)
                {
                    var shown = Saved().ClickPrimary;
                    InPanel(() => { Record("Shortcut: " + shown.Display, keys); Expect(!Saved().ClickPrimary.Equals(shown), "not recorded: " + string.Join("+", keys)); });
                    // Every modifier asked for is in what was saved, or the next step fails for a confusing reason.
                    var recorded = Saved().ClickPrimary.Display;
                    Expect(new[] { new { Key = Ctrl, Name = "Ctrl" }, new { Key = Alt, Name = "Alt" }, new { Key = Shift, Name = "Shift" } }
                        .All(m => keys.Contains(m.Key) == recorded.Contains(m.Name)), "recorded as " + recorded + " from " + string.Join("+", keys));
                    Scanned(() => Sys.Press(keys));
                    Choose("alpha");
                    Got("click:Alpha Button");
                    Thread.Sleep(500);
                    NoScan(() => Sys.Press(previous));
                    Sys.Press(Esc);
                    previous = keys;
                }
                OpenPanel();
                var last = Saved().ClickPrimary;
                Record("Shortcut: " + last.Display, 'U');
                Expect(Saved().ClickPrimary.Equals(last), "a letter on its own was accepted");
                Shot("set-panel-refused-letter");
                Sys.Press(Esc);
                Thread.Sleep(500);
                Use("Reset Shortcut");
                WaitFor(() => Saved().ClickPrimary.Equals(new Settings().ClickPrimary), 4000, "not reset");
                ClosePanel();
                Fresh();
                Labels();
                Sys.Press(Esc);
                NoScan(() => Sys.Press(previous));
            });
            Check("Run as administrator on and off", () =>
            {
                OpenPanel();
                Flip("Run as administrator", s => s.RunAsAdmin, true);
                // Open at login never follows it: an ordinary startup entry, and no task.
                Use("Open at login");
                WaitFor(() => RunValue() != null, 10000, "no startup entry");
                Expect(RunValue().Contains("--login") && TaskXml() == "", "starts elevated at sign-in: " + RunValue() + TaskXml());
                Flip("Run as administrator", s => s.RunAsAdmin, false);
                Use("Open at login");
                WaitFor(() => RunValue() == null, 8000, "startup entry left behind");
                Expect(!_hackey.HasExited && PanelOpen, "HacKey or its panel went away");
                ClosePanel();
            });
            Check("an elevated startup task from an earlier build becomes an ordinary entry", () =>
            {
                Stop();
                using (var made = Process.Start(new ProcessStartInfo("schtasks.exe", "/create /f /tn HacKey /sc onlogon /rl highest /tr \"" + _exe + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                    made.WaitForExit();
                Expect(TaskXml() != "", "could not set up the old task");
                File.Delete(_log);
                _hackey = Process.Start(_exe, Arguments);
                WaitFor(() => TaskXml() == "" && RunValue() != null && RunValue().Contains("--login"), 20000, "still starts elevated: " + RunValue());
                Fresh();
                OpenPanel();
                Use("Open at login");
                WaitFor(() => RunValue() == null, 8000, "startup entry left behind");
                ClosePanel();
            });
            Check("changes are still there after quitting and starting again", () =>
            {
                InPanel(() =>
                {
                    Pick("Label size", s => (int)s.LabelSize, (int)LabelSize.Large);
                    Flip("Search by name", s => s.LabelsOnlyMode, true);
                });
                Stop();
                File.Delete(_log);
                _hackey = Process.Start(_exe, Arguments);
                WaitFor(() => ReadLog().Contains("ready"), 20000, "HacKey did not start");
                Thread.Sleep(800);
                Fresh();
                Expect(Saved().LabelSize == LabelSize.Large && Saved().LabelsOnlyMode, "forgotten");
                Sys.Type(LabelOf(Show(), "Alpha Button"));
                Got("click:Alpha Button");
            });
            Check("Restore defaults puts every choice back", () =>
            {
                OpenPanel();
                Use("Restore defaults");
                var wanted = new Settings { WelcomeShown = true }.ToJson();
                WaitFor(() => Saved().ToJson() == wanted, 4000, "left: " + Saved().ToJson());
                ClosePanel();
            });
            Check("Settings in the tray menu opens the panel", () =>
            {
                var icon = TrayIcon();
                Expect(icon != null, "no HacKey icon in the notification area");
                var r = icon.Current.BoundingRectangle;
                Sys.RightClick((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
                Thread.Sleep(1500);
                var entry = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>()
                    .Where(w => w.Current.ProcessId == _hackey.Id)
                    .SelectMany(w => w.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>())
                    .FirstOrDefault(e => e.Current.Name == "Settings");
                Expect(entry != null, "no Settings entry");
                var q = entry.Current.BoundingRectangle;
                Sys.Click((int)(q.X + q.Width / 2), (int)(q.Y + q.Height / 2));
                WaitFor(() => PanelOpen, 8000, "the panel did not open");
                ClosePanel();
            });
        }
    }
}
