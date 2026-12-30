using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using HacKey.Core;
using Microsoft.Win32;

namespace HacKey.E2E
{
    internal sealed class Seen
    {
        public string Label, Role, Title;
    }

    internal static partial class Program
    {
        private static string _exe, _out, _settings, _log;
        private static Process _hackey;
        private static Fixture _fixture;
        private static string _seenInPanel;
        private static int _passed, _failed;
        private static readonly StringBuilder Report = new StringBuilder();

        private const int Ctrl = 0xA2, Shift = 0xA0, Alt = 0xA4, Win = 0x5B, Enter = 0x0D, Esc = 0x1B, Tab = 0x09, Caps = 0x14, Semicolon = 0xBA, Quote = 0xDE;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args[0] == "--cover") return Cover(args.Skip(1).Select(int.Parse).ToArray());
            _exe = Path.GetFullPath(args[0]);
            _out = Path.GetFullPath(args.Length > 1 ? args[1] : "e2e-out");
            var only = args.Length > 2 ? args[2] : "all";
            Directory.CreateDirectory(_out);
            _settings = Path.Combine(_out, "settings.json");
            _log = Path.Combine(_out, "hackey.log");
            Say("Windows " + Environment.OSVersion.Version + ", screen " + System.Windows.Forms.Screen.PrimaryScreen.Bounds.Size);
            try
            {
                ClearTheDesktop();
                new Thread(() => { while (true) { CloseStrays(); Thread.Sleep(500); } }) { IsBackground = true }.Start();
                _fixture = Fixture.Start();
                KeyTap.Start();
                Func<string, bool> wanted = mode => only.Split(',').Contains(mode);
                if (only == "all" || only == "fixture") FixtureTests();
                if (only == "all" || wanted("stress")) StressTests();
                if (wanted("display")) DisplayTests();
                if (wanted("monitors")) MonitorTests();
                if (wanted("layouts")) LayoutTests();
                if (wanted("thirdparty")) ThirdPartyTests();
                if (wanted("extras")) ExtraTests();
                if (wanted("more")) MoreTests();
                if (wanted("settings")) ToggleTests();
                if (only == "all" || only == "panel") PanelTests();
                if (only == "all" || wanted("tray")) TrayTests();
                if (only == "all" || only == "apps") AppTests();
                if (only == "install") InstallTests();
                if (only == "update") UpdateTest(Path.GetFullPath(args[3]));
            }
            catch (Exception error) { _failed++; Say("FAIL harness: " + error); }
            finally { Stop(); Sys.ReleaseModifiers(); }
            Say(_passed + " passed, " + _failed + " failed");
            File.WriteAllText(Path.Combine(_out, "results.txt"), Report.ToString());
            return _failed == 0 ? 0 : 1;
        }

        /// <summary>Another program's window lying over part of the fixture.</summary>
        private static int Cover(int[] r)
        {
            System.Windows.Forms.Application.Run(new CoverForm(new Rectangle(r[0], r[1], r[2], r[3])));
            return 0;
        }

        private static void Say(string line) { Console.WriteLine(line); Report.AppendLine(line); }

        /// <summary>Hosted runner images can start with a sign-in prompt over everything. CI only: never on a person's PC.</summary>
        private static void ClearTheDesktop()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            CloseStrays();
            for (int attempt = 0; attempt < 6; attempt++)
            {
                var window = Sys.GetForegroundWindow();
                if (Sys.ForegroundTitle == "Start" || Sys.ForegroundTitle == "Search") { Sys.Press(Esc); Thread.Sleep(2000); continue; }
                if (window == IntPtr.Zero || Sys.ForegroundTitle != "Microsoft account") return;
                int id;
                Sys.GetWindowThreadProcessId(window, out id);
                using (var process = Process.GetProcessById(id))
                {
                    Say("closing the runner's '" + Sys.ForegroundTitle + "' window (" + process.ProcessName + ")");
                    if (attempt < 1) Sys.PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
                    else process.Kill();
                }
                Thread.Sleep(3000);
            }
        }

        /// <summary>The job's own console can jump in front on the ARM image.</summary>
        private static void MinimiseTerminal()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            var terminal = Sys.FindWindow("CASCADIA_HOSTING_WINDOW_CLASS", null);
            if (terminal != IntPtr.Zero) Sys.ShowWindow(terminal, 6);
        }

        /// <summary>
        /// The ARM image keeps opening a WSL install prompt that takes the keyboard, on a timer. Only there:
        /// on the x64 image the runner itself lives in Windows Terminal.
        /// </summary>
        private static int _straysClosed;

        private static void CloseStrays()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            // Windows' own "temporary paging file" notice, which some runners show minutes after starting.
            // Closing it opens "Performance Options", which goes the same way.
            foreach (var title in new[] { "System Properties", "Performance Options" })
            {
                var notice = Sys.FindWindow("#32770", title);
                if (notice == IntPtr.Zero || !Sys.IsWindowVisible(notice)) continue;
                Say("    (closed the runner's '" + title + "' window)");
                Sys.PostMessage(notice, 0x10, IntPtr.Zero, IntPtr.Zero);
                Interlocked.Increment(ref _straysClosed);
                Thread.Sleep(1000);
            }
            // RUNNER_ARCH, not RuntimeInformation: .NET Framework 4.8 can report x64 on an ARM machine.
            if (Environment.GetEnvironmentVariable("RUNNER_ARCH") != "ARM64") return;
            foreach (var name in new[] { "wsl", "WindowsTerminal" })
                foreach (var stray in Process.GetProcessesByName(name))
                {
                    try { stray.Kill(); stray.WaitForExit(5000); Interlocked.Increment(ref _straysClosed); Say("    (closed the runner's " + name + ")"); }
                    catch (Exception error) { Say("    (could not close " + name + ": " + error.Message + ")"); }
                }
        }

        // ---- running HacKey ----

        private static void Start(Action<Settings> edit = null)
        {
            Stop();
            CloseStrays();
            var settings = new Settings { WelcomeShown = true };
            if (edit != null) edit(settings);
            SettingsFile.Save(settings, _settings);
            File.Delete(_log);
            _hackey = Process.Start(_exe, Arguments);
            WaitFor(() => ReadLog().Contains("ready"), 20000, "HacKey did not start");
            KeyTap.Reinstall();
            Thread.Sleep(800);
        }

        private static string Arguments { get { return "--settings \"" + _settings + "\" --log \"" + _log + "\""; } }

        private static void Stop()
        {
            if (_hackey == null) return;
            if (!_hackey.HasExited)
            {
                // Asked to quit, it takes its tray icon with it; a killed copy leaves a dead one behind.
                EventWaitHandle quit;
                if (EventWaitHandle.TryOpenExisting(@"Local\HacKey.quit", out quit)) using (quit) quit.Set();
                if (!_hackey.WaitForExit(3000)) { Say("    (had to kill HacKey)"); _hackey.Kill(); _hackey.WaitForExit(5000); }
            }
            _hackey = null;
        }

        private static string ReadLog()
        {
            try
            {
                using (var stream = new FileStream(_log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
            catch (IOException) { return ""; }
        }

        private static Settings Saved() { return SettingsFile.Load(_settings); }

        private static void WaitFor(Func<bool> done, int milliseconds, string failure)
        {
            var watch = Stopwatch.StartNew();
            while (!done())
            {
                if (watch.ElapsedMilliseconds > milliseconds) throw new Exception(failure);
                Thread.Sleep(50);
            }
        }

        private static void Expect(bool condition, string failure) { if (!condition) throw new Exception(failure); }

        /// <summary>Waits for the scan that follows <paramref name="act"/> and returns what it labelled.</summary>
        private static List<Seen> Scanned(Action act, string mode = "Click")
        {
            int from = ReadLog().Length;
            act();
            WaitFor(() => ReadLog().Substring(from).Contains(mode + " scan took"), 15000, "no " + mode + " scan happened");
            Thread.Sleep(500);
            var text = ReadLog().Substring(from);
            text = text.Substring(text.LastIndexOf(mode + " scan took", StringComparison.Ordinal));
            return text.Split('\n').Where(l => l.Contains("target\t")).Select(l => l.Split('\t'))
                .Select(p => new Seen { Label = p[1], Role = p[2], Title = p[3] }).ToList();
        }

        private static List<Seen> Show() { return Scanned(() => Sys.Press(Ctrl, Shift, 'K')); }

        private static void NoScan(Action act)
        {
            int from = ReadLog().Length;
            act();
            Thread.Sleep(1500);
            Expect(!ReadLog().Substring(from).Contains("scan took"), "labels appeared but must not");
        }

        private static void Got(string what)
        {
            WaitFor(() => _fixture.Recorded.Contains(what), 5000, "expected " + what + ", got [" + string.Join(", ", _fixture.Recorded) + "]");
        }

        private static string Notes { get { return _fixture.On(() => _fixture.Notes.Text); } }

        private static Rectangle ScreenRect(System.Windows.Forms.Control control)
        {
            return _fixture.On(() => control.RectangleToScreen(control.ClientRectangle));
        }

        private static void Point(System.Windows.Forms.Control control)
        {
            var r = ScreenRect(control);
            Sys.Hover(r.X + r.Width / 2, r.Y + r.Height / 2);
        }

        private static void ClickOn(System.Windows.Forms.Control control)
        {
            var r = ScreenRect(control);
            Sys.Click(r.X + r.Width / 2, r.Y + r.Height / 2);
        }

        /// <summary>The fixture in front with nothing open, typed or held.</summary>
        private static void Fresh()
        {
            Sys.ReleaseModifiers();
            MinimiseTerminal();
            Sys.Press(Esc);
            var handle = _fixture.On(() => _fixture.Handle);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                // Hosted runners have windows of their own that pop up: get them out of the way. CI only.
                var other = Sys.GetForegroundWindow();
                if (other != handle && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Sys.IsWindowVisible(other)
                    && Sys.ForegroundTitle.Length > 0 && !Sys.ForegroundTitle.StartsWith("HacKey"))
                {
                    Say("  (minimising '" + Sys.ForegroundTitle + "')");
                    Sys.ShowWindow(other, 6);
                }
                _fixture.Do(() => { _fixture.TopMost = true; _fixture.TopMost = false; _fixture.Activate(); });
                Sys.SetForegroundWindow(handle);
                var r = _fixture.On(() => _fixture.Bounds);
                Sys.Click(r.X + 300, r.Y + 10);
                if (Sys.GetForegroundWindow() == handle) break;
                Thread.Sleep(1000);
            }
            _fixture.Do(() => { _fixture.Notes.Clear(); _fixture.ActiveControl = null; });
            WaitFor(() => Sys.GetForegroundWindow() == handle, 5000, "the fixture is not in front: " + Sys.ForegroundTitle);
            Thread.Sleep(200);
            _fixture.ClearRecorded();
        }

        private static void Check(string name, Action body, bool fresh = true)
        {
            int strays = _straysClosed;
            // Only when the runner's own window demonstrably got in the way, and only once.
            for (int attempt = 0; ; attempt++)
            try
            {
                if (fresh) Fresh();
                body();
                _passed++;
                Say((attempt == 0 ? "PASS " : "PASS (second try) ") + name);
                return;
            }
            catch (Exception error)
            {
                Thread.Sleep(1500);
                CloseStrays();
                if (attempt == 0 && strays != _straysClosed)
                {
                    Say("RETRY " + name + ": the runner's window interrupted (" + error.Message + ")");
                    Sys.ReleaseModifiers();
                    Sys.Press(Esc);
                    continue;
                }
                _failed++;
                Say("FAIL " + name + ": " + error.Message + " (in front: " + Sys.ForegroundTitle + ")");
                Say("    | fixture: notes '" + Notes + "', long text at line " + _fixture.TopLine + "; HacKey running: " + (_hackey != null && !_hackey.HasExited)
                    + "; wheel [" + string.Join(", ", _fixture.Wheel.ToArray()) + "]");
                Say("    | system: " + KeyTap.Recent);
                lock (_fixture.Messages) Say("    | keys: " + string.Join(", ", _fixture.Messages.ToArray()));
                var lines = ReadLog().Split('\n').Where(l => !l.Contains("target\t")).ToArray();
                foreach (var line in lines.Skip(Math.Max(0, lines.Length - 40))) Say("    | " + line.TrimEnd());
                Sys.Screenshot(Path.Combine(_out, "fail-" + _failed + ".png"));
                Sys.ReleaseModifiers();
                Sys.Press(Esc);
                return;
            }
        }

        private static void Shot(string name) { Thread.Sleep(300); Sys.Screenshot(Path.Combine(_out, name + ".png")); }

        private static string LabelOf(IEnumerable<Seen> seen, string title)
        {
            var found = seen.FirstOrDefault(s => s.Title == title);
            if (found == null) throw new Exception("'" + title + "' got no label; labelled: " + string.Join(", ", seen.Select(s => s.Title)));
            return found.Label;
        }

        private static void Choose(string name, params int[] modifiers)
        {
            Sys.Type(name);
            Sys.Press(modifiers.Concat(new[] { Enter }).ToArray());
        }

        // ---- the tests ----

        private static void FixtureTests()
        {
            Start();
            Check("Ctrl+Shift+K labels the window in front, its menu bar and the taskbar", () =>
            {
                var seen = Show();
                foreach (var title in new[] { "Alpha Button", "Bravo Button", "Delta Menu", "Charlie Check", "Notes field", "File" }) LabelOf(seen, title);
                Expect(seen.Any(s => s.Role == "TaskbarItem"), "no taskbar labels");
                Expect(seen.Select(s => s.Label).Distinct().Count() == seen.Count, "labels repeat");
                Expect(seen.Select(s => s.Label.Length).Distinct().Count() == 1, "labels differ in length");
                Shot("labels");
                Sys.Press(Esc);
            });
            Check("nothing hidden behind another program's window is labelled", () =>
            {
                var r = ScreenRect(_fixture.Hidden);
                // UseShellExecute off: it shares this console. A console of its own would be a Windows Terminal
                // window on the ARM runner, which the clean-up of stray terminals closes, cover and all.
                using (var cover = Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,
                    "--cover " + (r.X - 6) + " " + (r.Y - 6) + " " + (r.Width + 12) + " " + (r.Height + 12)) { UseShellExecute = false }))
                {
                    try
                    {
                        WaitFor(() => Sys.IsWindowVisible(Sys.FindWindow(null, "HacKey Cover")), 30000, "the covering window did not appear");
                        Thread.Sleep(500);
                        // The new program may have taken the keyboard: give it back to the fixture.
                        var bounds = _fixture.On(() => _fixture.Bounds);
                        Sys.Click(bounds.X + 300, bounds.Y + 10);
                        var seen = Show();
                        Shot("covered");
                        LabelOf(seen, "Alpha Button");
                        Expect(seen.All(s => s.Title != "Hidden Button"), "a covered button got a label");
                        Sys.Press(Esc);
                    }
                    finally { cover.Kill(); }
                }
            });
            Check("typing a name and Enter clicks it", () => { Show(); Sys.Type("bravo"); Shot("search"); Sys.Press(Enter); Got("click:Bravo Button"); });
            Check("Shift+Enter right-clicks", () => { Show(); Choose("bravo", Shift); Got("right:Bravo Button"); });
            Check("Ctrl+Enter ctrl-clicks", () => { Show(); Choose("bravo", Ctrl); Got("ctrl:Bravo Button"); });
            Check("a check box is clicked", () => { Show(); Choose("charlie"); Got("check:True"); });
            Check("the second shortcut Ctrl+Alt+K also works", () => { Scanned(() => Sys.Press(Ctrl, Alt, 'K')); Choose("alpha"); Got("click:Alpha Button"); });
            Check("Alt+letters pick a label and the menu bar stays quiet", () =>
            {
                var label = LabelOf(Show(), "Alpha Button");
                Sys.Down(Alt);
                Sys.Type(label);
                Sys.Up(Alt);
                Got("click:Alpha Button");
                Thread.Sleep(300);
                Expect(!Sys.InMenuMode, "the menu bar lit up");
            });
            Check("twenty Alt+letter picks in a row, Alt let go at once, never light the menu", () =>
            {
                for (int i = 0; i < 20; i++)
                {
                    _fixture.ClearRecorded();
                    var label = LabelOf(Show(), "Alpha Button");
                    Sys.Down(Alt);
                    Sys.Type(label);
                    // Let go at a different moment each time: during the click as well as after it.
                    Thread.Sleep(i * 7);
                    Sys.Up(Alt);
                    Got("click:Alpha Button");
                    Thread.Sleep(250);
                    Expect(!Sys.InMenuMode, "pick " + (i + 1) + ": the menu bar lit up");
                    Expect((Sys.GetAsyncKeyState(Alt) & 0x8000) == 0, "pick " + (i + 1) + ": Alt is stuck down");
                }
            });
            Check("labels still come and click while HacKey's panel thread is stuck", () =>
            {
                _fixture.ClearRecorded();
                int process;
                // The panel's window, shown or not, belongs to HacKey's UI thread. Stop it dead.
                var panel = Sys.FindWindow(null, "HacKey");
                Expect(panel != IntPtr.Zero, "no panel window");
                var thread = Sys.OpenThread(2, false, Sys.GetWindowThreadProcessId(panel, out process));
                Expect(thread != IntPtr.Zero && process == _hackey.Id, "no UI thread to stop");
                try
                {
                    Sys.SuspendThread(thread);
                    Show();
                    Choose("alpha");
                    Got("click:Alpha Button");
                }
                finally
                {
                    Sys.ResumeThread(thread);
                    Sys.CloseHandle(thread);
                }
            });
            Check("Tab moves the highlight to the next match", () =>
            {
                Show();
                Sys.Type("button");
                Sys.Press(Tab);
                Shot("highlight");
                Sys.Press(Enter);
                Got("click:Bravo Button");
            });
            Check("keys typed for HacKey never reach the app; Esc leaves", () =>
            {
                ClickOn(_fixture.Notes);
                Show();
                Sys.Type("zz");
                Sys.Press(Esc);
                Sys.Type("ok");
                WaitFor(() => Notes == "ok", 3000, "text box holds '" + Notes + "'");
            });
            Check("Enter with nothing typed does nothing", () =>
            {
                ClickOn(_fixture.Notes);
                Show();
                Sys.Press(Enter);
                Thread.Sleep(500);
                Expect(_fixture.Recorded.Length == 0 && Notes == "", "something happened");
                Sys.Press(Esc);
            });
            Check("the same shortcut again hides the labels", () =>
            {
                ClickOn(_fixture.Notes);
                Show();
                Sys.Press(Ctrl, Shift, 'K');
                Sys.Type("hi");
                WaitFor(() => Notes == "hi", 3000, "text box holds '" + Notes + "'");
            });
            Check("a mouse click leaves and typing goes to the app", () =>
            {
                Show();
                ClickOn(_fixture.Notes);
                Sys.Type("hi");
                WaitFor(() => Notes == "hi", 3000, "text box holds '" + Notes + "'");
            });
            Check("a Ctrl shortcut leaves and still reaches the app", () =>
            {
                ClickOn(_fixture.Notes);
                Sys.Type("abc");
                Show();
                Sys.Press(Ctrl, 'A');
                Sys.Type("x");
                WaitFor(() => Notes == "x", 3000, "text box holds '" + Notes + "'");
            });
            Check("clicking a text field leaves you typing in it", () =>
            {
                Show();
                Choose("notes");
                Thread.Sleep(600);
                Sys.Type("typed");
                WaitFor(() => Notes == "typed", 3000, "text box holds '" + Notes + "'");
            });
            Check("a menu-bar menu: only its items are labelled", () =>
            {
                Show();
                Choose("file");
                WaitFor(() => Sys.IsWindowVisible(Sys.FindWindow("#32768", null)), 10000, "the File menu did not open");
                Thread.Sleep(300);
                var items = Show();
                Shot("menu");
                Expect(items.Count == 2 && items.All(s => s.Role == "MenuItem"), "labelled: " + string.Join(", ", items.Select(s => s.Role + " " + s.Title)));
                Choose("open");
                Got("menu:open");
            });
            Check("a right-click menu: its items are labelled and clicked", () =>
            {
                Show();
                Choose("delta", Shift);
                // "#32768" is the window class of a Win32 menu.
                WaitFor(() => Sys.IsWindowVisible(Sys.FindWindow("#32768", null)), 10000, "the right-click opened no menu");
                Thread.Sleep(300);
                var items = Show();
                LabelOf(items, "Rename Item");
                Expect(items.All(s => s.Role == "MenuItem"), "more than the menu was labelled");
                Choose("rename");
                Got("context:rename");
            });
            Check("no modifier is left stuck", () =>
            {
                foreach (var vk in new[] { Ctrl, Shift, Alt, Win })
                    Expect((Sys.GetAsyncKeyState(vk) & 0x8000) == 0, "key " + vk + " is down");
            });
            Check("dark appearance draws", () =>
            {
                Start(s => { s.Appearance = AppearanceMode.Dark; s.LabelSize = LabelSize.Large; });
                Fresh();
                Show();
                Sys.Type("b");
                Shot("labels-dark-large");
                Sys.Press(Esc);
            });

            Start(s => s.OptionTapClick = true);
            Check("tapping Alt shows the letters, opens no menu bar", () =>
            {
                Scanned(() => Sys.Press(Alt));
                Expect(!Sys.InMenuMode, "the menu bar lit up");
                Choose("alpha");
                Got("click:Alpha Button");
            });
            Check("thirty Alt taps in a row each show the letters", () =>
            {
                for (int i = 0; i < 30; i++)
                {
                    try { Scanned(() => Sys.Press(Alt)); }
                    catch (Exception error) { throw new Exception("tap " + (i + 1) + ": " + error.Message); }
                    Sys.Press(Esc);
                    Thread.Sleep(200);
                }
                Expect(!Sys.InMenuMode, "the menu bar lit up");
            });
            Check("tapping Alt again hides them", () =>
            {
                ClickOn(_fixture.Notes);
                Scanned(() => Sys.Press(Alt));
                Sys.Press(Alt);
                Thread.Sleep(300);
                Expect(!Sys.InMenuMode, "the menu bar lit up");
                Sys.Type("hi");
                WaitFor(() => Notes == "hi", 3000, "text box holds '" + Notes + "'");
            });
            Check("holding Alt is not a tap", () => NoScan(() => { Sys.Down(Alt); Thread.Sleep(800); Sys.Up(Alt); }));

            Start(s => s.LabelsOnlyMode = true);
            Check("labels only: a complete label clicks at once", () =>
            {
                Sys.Type(LabelOf(Show(), "Alpha Button"));
                Got("click:Alpha Button");
            });

            Start(s => s.ReturnToClick = false);
            Check("without Enter: clicks by itself when one match is left", () => { Show(); Sys.Type("alpha"); Got("click:Alpha Button"); });

            Start(s => s.ContinuousMode = true);
            Check("continuous mode labels again after a click, until Esc", () =>
            {
                Show();
                Scanned(() => Choose("alpha"));
                Got("click:Alpha Button");
                Choose("bravo");
                Got("click:Bravo Button");
                Thread.Sleep(900);
                Sys.Press(Esc);
                ClickOn(_fixture.Notes);
                Sys.Type("hi");
                WaitFor(() => Notes == "hi", 3000, "text box holds '" + Notes + "'");
            });

            Start(s => s.TypingScrollEnabled = true);
            Check("forty Alt scrolls, Alt let go at different moments, never light the menu or stick", () =>
            {
                ClickOn(_fixture.Notes);
                Point(_fixture.Long);
                for (int i = 0; i < 40; i++)
                {
                    Sys.Down(Alt);
                    Sys.Press(i % 2 == 0 ? Quote : Semicolon);
                    Thread.Sleep(i % 8 * 9);
                    Sys.Up(Alt);
                    Thread.Sleep(200);
                    Expect(!Sys.InMenuMode, "scroll " + (i + 1) + ": the menu bar lit up");
                    Expect((Sys.GetAsyncKeyState(Alt) & 0x8000) == 0, "scroll " + (i + 1) + ": Alt is stuck down");
                }
                Expect(Notes == "", "typed '" + Notes + "'");
            });
            Check("Alt+' scrolls down and Alt+; scrolls up under the pointer", () =>
            {
                _fixture.Do(() => { _fixture.Long.Select(0, 0); _fixture.Long.ScrollToCaret(); });
                var before = _fixture.On(() => _fixture.Long.TextLength);
                ClickOn(_fixture.Notes);
                Point(_fixture.Long);
                Sys.Press(Alt, Quote);
                Sys.Press(Alt, Quote);
                WaitFor(() => _fixture.TopLine > 0, 3000, "did not scroll down");
                int down = _fixture.TopLine;
                Sys.Press(Alt, Semicolon);
                WaitFor(() => _fixture.TopLine < down, 3000, "did not scroll up");
                Expect(!Sys.InMenuMode, "the menu bar lit up");
                var after = _fixture.On(() => _fixture.Long.TextLength);
                Expect(Notes == "" && after == before, "typed '" + Notes + "', length " + before + " -> " + after);
            });

            Start(s => { s.TypingScrollEnabled = true; s.TypingScrollHold = ScrollHold.CtrlAlt; });
            Check("two held keys + letters scroll while typing", () =>
            {
                _fixture.Do(() => { _fixture.Long.Select(0, 0); _fixture.Long.ScrollToCaret(); });
                Point(_fixture.Long);
                NoScan(() => Sys.Press(Ctrl, Alt, 'K'));
                Expect(_fixture.TopLine > 0, "did not scroll");
            });

            Start(s => { s.ArrowLayerEnabled = true; s.CapsLockAsOption = true; });
            Check("arrow keys while typing: move, select, jump", () =>
            {
                ClickOn(_fixture.Notes);
                Sys.Type("hello");
                Sys.Press(Alt, 'J');
                WaitFor(() => _fixture.On(() => _fixture.Notes.SelectionStart) == 4, 3000, "did not move left");
                Sys.Press(Shift, Alt, 'J');
                WaitFor(() => _fixture.On(() => _fixture.Notes.SelectionLength) == 1, 3000, "did not select");
                Sys.Press(Ctrl, Alt, 'J');
                WaitFor(() => _fixture.On(() => _fixture.Notes.SelectionStart) == 0, 3000, "did not jump to the start");
                Expect(Notes == "hello" && !Sys.InMenuMode, "typed '" + Notes + "' or the menu lit up");
            });
            Check("Caps Lock works as Alt and does not toggle capitals", () =>
            {
                int toggled = Sys.GetKeyState(Caps) & 1;
                ClickOn(_fixture.Notes);
                Sys.Type("hello");
                Sys.Press(Caps, 'J');
                WaitFor(() => _fixture.On(() => _fixture.Notes.SelectionStart) == 4, 3000, "did not move left");
                Expect((Sys.GetKeyState(Caps) & 1) == toggled, "Caps Lock changed state");
                Expect((Sys.GetAsyncKeyState(Alt) & 0x8000) == 0 && !Sys.InMenuMode, "Alt stuck or menu lit");
            });

            Start(s => s.IgnoredApps.Add("hackeye2e"));
            Check("turned off in an app: the shortcut does nothing there", () => NoScan(() => Sys.Press(Ctrl, Shift, 'K')));

            Start(s => s.ScrollModeEnabled = true);
            Check("scroll mode scrolls and Esc leaves", () =>
            {
                _fixture.Do(() => { _fixture.Long.Select(0, 0); _fixture.Long.ScrollToCaret(); });
                Scanned(() => Sys.Press(Ctrl, Shift, 'J'), "Scroll");
                Point(_fixture.Long);
                Sys.Press('J');
                Sys.Press('J');
                Shot("scroll-mode");
                WaitFor(() => _fixture.TopLine > 0, 3000, "did not scroll");
                Sys.Press(Esc);
            });
        }

        // ---- the panel, through UI Automation as a screen reader would ----

        /// <summary>The control with this name. A row's caption can share it, so one that can be used wins.</summary>
        private static AutomationElement PanelElement(string name)
        {
            // The ARM runner's own window takes the keyboard, and the panel rightly closes. Only then, open it again.
            var last = ReadLog().Split('\n').LastOrDefault(l => l.Contains(" panel "));
            if (last != null && (last.Contains("lost focus to windowsterminal") || last.Contains("lost focus to wsl")))
            {
                Say("    (the runner's window closed the panel: opening it again)");
                CloseStrays();
                OpenPanel();
            }
            AutomationElement found = null;
            _seenInPanel = "nothing looked at";
            var watch = Stopwatch.StartNew();
            while (found == null && watch.ElapsedMilliseconds < 8000)
            {
                var window = Sys.FindWindow(null, "HacKey");
                if (window != IntPtr.Zero && Sys.IsWindowVisible(window))
                {
                    try
                    {
                        var all = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().ToList();
                        found = all.FirstOrDefault(e => (name.EndsWith("*") ? e.Current.Name.StartsWith(name.TrimEnd('*')) : e.Current.Name == name) && e.Current.ControlType != ControlType.Text);
                        _seenInPanel = all.Count + " elements: " + string.Join(" | ", all.Select(e => e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "") + ":" + e.Current.Name));
                    }
                    catch (Exception error) { _seenInPanel = error.GetType().Name + " " + error.Message; }
                }
                else _seenInPanel += " [window " + window + " not visible]";
                if (found == null) Thread.Sleep(300);
            }
            if (found == null) throw new Exception("no '" + name + "' control in the panel; in front '" + Sys.ForegroundTitle + "'; last seen " + (_seenInPanel.Length > 1500 ? _seenInPanel.Substring(0, 1500) : _seenInPanel));
            return found;
        }

        private static void Use(string name)
        {
            var element = PanelElement(name);
            object pattern;
            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern)) ((TogglePattern)pattern).Toggle();
            else if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) ((InvokePattern)pattern).Invoke();
            else throw new Exception("'" + name + "' cannot be pressed");
            Thread.Sleep(600);
        }

        private static void OpenPanel()
        {
            var second = Process.Start(_exe, Arguments);
            Expect(second.WaitForExit(15000), "a second copy stayed running");
            WaitFor(() => { var w = Sys.FindWindow(null, "HacKey"); return w != IntPtr.Zero && Sys.IsWindowVisible(w); }, 8000, "the panel did not open");
            Thread.Sleep(500);
        }

        private static string RunValue()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                return key == null ? null : key.GetValue("HacKey") as string;
        }

        private static void PanelTests()
        {
            Start(s => s.Appearance = AppearanceMode.Light);
            Check("a second start opens the first copy's panel, in front", () =>
            {
                OpenPanel();
                Shot("panel");
                Expect(Sys.ForegroundTitle == "HacKey", "in front: " + Sys.ForegroundTitle);
            });
            Check("shortcuts do nothing inside HacKey's own panel", () => NoScan(() => Sys.Press(Ctrl, Shift, 'K')), false);
            Check("a switch in the panel is saved", () =>
            {
                Use("Search by name");
                WaitFor(() => Saved().LabelsOnlyMode, 3000, "not saved");
                Thread.Sleep(1000);
                Expect(Sys.IsWindowVisible(Sys.FindWindow(null, "HacKey")), "the panel closed after a change");
                Use("Search by name");
                WaitFor(() => !Saved().LabelsOnlyMode, 3000, "not saved");
            }, false);
            Check("the keyboard stays put after a change; arrows elsewhere leave the appearance; Esc closes only a list", () =>
            {
                OpenPanel();
                PanelElement("Continuous mode").SetFocus();
                Thread.Sleep(300);
                Sys.Press(Vk.Space);
                WaitFor(() => Saved().ContinuousMode, 4000, "Space did not switch it on");
                Thread.Sleep(600);
                // No Tab, no focusing again: the panel was rebuilt and must have kept the keyboard there.
                Sys.Press(Vk.Space);
                WaitFor(() => !Saved().ContinuousMode, 4000, "focus was lost after the change");
                Thread.Sleep(600);
                var before = Saved().Appearance;
                PanelElement("Shortcut: Ctrl+Shift+K").SetFocus();
                Thread.Sleep(300);
                for (int i = 0; i < 3; i++) Sys.Press(Vk.Up);
                Thread.Sleep(600);
                Expect(Saved().Appearance == before, "arrow keys changed the appearance");
                PanelElement("Label size").SetFocus();
                Thread.Sleep(300);
                Sys.Press(Alt, Vk.Down);
                Thread.Sleep(600);
                Sys.Press(Esc);
                Thread.Sleep(600);
                Expect(Sys.IsWindowVisible(Sys.FindWindow(null, "HacKey")), "Esc closed the panel, not just the list");
                Sys.Press(Esc);
                WaitFor(() => !Sys.IsWindowVisible(Sys.FindWindow(null, "HacKey")), 5000, "Esc did not close the panel");
                OpenPanel();
            }, false);
            Check("recording a shortcut, refusing a system one, resetting", () =>
            {
                Use("Shortcut: Ctrl+Shift+K");
                Sys.Press(Ctrl, Shift, 'U');
                WaitFor(() => Saved().ClickPrimary.Code == 'U', 3000, "not recorded");
                Thread.Sleep(500);
                Use("Shortcut: Ctrl+Shift+U");
                Sys.Press(Ctrl, 'C');
                Thread.Sleep(600);
                Expect(Saved().ClickPrimary.Code == 'U', "a system shortcut was accepted");
                Shot("panel-refused");
                Sys.Press(Esc);
                Thread.Sleep(600);
                Use("Reset Shortcut");
                WaitFor(() => Saved().ClickPrimary.Code == 'K', 3000, "not reset");
            }, false);
            Check("Open at login is set and removed", () =>
            {
                Use("Open at login");
                WaitFor(() => RunValue() != null, 8000, "no startup entry");
                Expect(RunValue().Contains("HacKey.exe") && RunValue().EndsWith("--login"), RunValue());
                Use("Open at login");
                WaitFor(() => RunValue() == null, 8000, "startup entry left behind");
            }, false);
            Check("Restore defaults", () =>
            {
                Use("Search by name");
                Use("Restore defaults");
                WaitFor(() => !Saved().LabelsOnlyMode && Saved().Appearance == AppearanceMode.System, 3000, "not restored");
            }, false);
            Start(s => { s.Appearance = AppearanceMode.Dark; s.TypingScrollEnabled = true; s.ArrowLayerEnabled = true; });
            Check("the panel in dark appearance", () => { OpenPanel(); Shot("panel-dark"); }, false);
        }

        // ---- updating, against a local release feed (test builds only) ----

        private static void UpdateTest(string newer)
        {
            var install = Path.Combine(_out, "install");
            var release = Path.Combine(_out, "release");
            Directory.CreateDirectory(install);
            Directory.CreateDirectory(release);
            var exe = Path.Combine(install, "HacKey.exe");
            var original = _exe;
            File.Copy(original, exe, true);
            _exe = exe;
            var zip = Path.Combine(release, "HacKey-Windows-9.9.9.zip");
            File.Delete(zip);
            using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(archive, newer, "HacKey.exe");
            string digest;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                digest = string.Concat(sha.ComputeHash(File.ReadAllBytes(zip)).Select(b => b.ToString("x2")));
            var sums = Path.Combine(release, Releases.SumsName);
            var feed = Path.Combine(release, "feed.json");
            File.WriteAllText(feed, "[{\"tag_name\":\"win-v9.9.9\",\"assets\":["
                + "{\"name\":\"HacKey-Windows-9.9.9.zip\",\"browser_download_url\":\"" + new Uri(zip).AbsoluteUri + "\"},"
                + "{\"name\":\"" + Releases.SumsName + "\",\"browser_download_url\":\"" + new Uri(sums).AbsoluteUri + "\"}]}]");
            Environment.SetEnvironmentVariable("HACKEY_UPDATE_FEED", new Uri(feed).AbsoluteUri);
            Func<string> version = () => FileVersionInfo.GetVersionInfo(exe).FileVersion;

            Check("an unreachable or garbled release list says so and changes nothing", () =>
            {
                foreach (var text in new string[] { null, "<html>rate limited</html>" })
                {
                    var bad = Path.Combine(release, "bad.json");
                    File.Delete(bad);
                    if (text != null) File.WriteAllText(bad, text);
                    Environment.SetEnvironmentVariable("HACKEY_UPDATE_FEED", new Uri(bad).AbsoluteUri);
                    Start();
                    var before = version();
                    OpenPanel();
                    Use("Check for Updates");
                    Thread.Sleep(3000);
                    Expect(!_hackey.HasExited, "HacKey died");
                    Expect(version() == before, "something was installed");
                    Expect(Sys.FindWindow(null, "Could not update HacKey") != IntPtr.Zero, "no message said it failed");
                    Sys.Press(Enter);
                }
                Environment.SetEnvironmentVariable("HACKEY_UPDATE_FEED", new Uri(feed).AbsoluteUri);
            });
            Check("a download that does not match its checksum is refused", () =>
            {
                File.WriteAllText(sums, new string('0', 64) + "  HacKey-Windows-9.9.9.zip\n");
                Start();
                var before = version();
                OpenPanel();
                Use("Check for Updates");
                Thread.Sleep(3000);
                Shot("update-refused");
                Expect(Sys.FindWindow(null, "Could not update HacKey") != IntPtr.Zero, "no message said why");
                Expect(version() == before, "it installed anyway");
                Sys.Press(Enter);
            });
            Check("Check for Updates replaces the exe and starts the new one", () =>
            {
                File.WriteAllText(sums, digest + "  HacKey-Windows-9.9.9.zip\n");
                // A second try must update the old copy again, not the one the first try installed.
                Stop();
                foreach (var left in Process.GetProcessesByName("HacKey")) { left.Kill(); left.WaitForExit(5000); }
                File.Copy(original, exe, true);
                Start();
                var old = _hackey;
                OpenPanel();
                Use("Check for Updates");
                Expect(old.WaitForExit(20000), "the old copy did not quit");
                WaitFor(() => version().StartsWith("9.9.9"), 5000, "version is " + version());
                Func<Process[]> running = () => Process.GetProcessesByName("HacKey").Where(x => x.Id != old.Id).ToArray();
                WaitFor(() => running().Length == 1, 10000, "the new copy is not running");
                Thread.Sleep(2000);
                WaitFor(() => !File.Exists(exe + ".old"), 5000, "the old exe was left behind");
                _hackey = running()[0];
                Fresh();
                var seen = Show();
                LabelOf(seen, "Alpha Button");
                Sys.Press(Esc);
            });
        }

        // ---- programs HacKey did not come with ----

        private static List<Seen> ShowUntil(string title)
        {
            List<Seen> seen = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                seen = Show();
                if (seen.Any(s => s.Title.Contains(title))) return seen;
                Sys.Press(Esc);
                Thread.Sleep(1500);
            }
            throw new Exception("no label for '" + title + "'; labelled: " + string.Join(", ", seen.Select(s => s.Title)));
        }

        private static void CloseFront()
        {
            Sys.PostMessage(Sys.GetForegroundWindow(), 0x10, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(1000);
        }

        private static void AppTests()
        {
            Start();
            _fixture.Do(() => _fixture.WindowState = System.Windows.Forms.FormWindowState.Minimized);
            var edge = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
                .Select(f => Path.Combine(Environment.GetFolderPath(f), @"Microsoft\Edge\Application\msedge.exe")).FirstOrDefault(File.Exists);
            Check("Microsoft Edge: links and buttons of a web page", () =>
            {
                Expect(edge != null, "Edge is not installed here");
                var page = Path.Combine(_out, "page.html");
                File.WriteAllText(page, "<title>HacKey page</title><body style='font:20px sans-serif'><h1>Test page</h1>"
                    + "<p><a href='#one'>Alpha link</a> and <a href='#two'>Bravo link</a></p>"
                    + "<button onclick=\"document.title='pressed it'\">Zulu button</button><p><input aria-label='Query box'></p>");
                var browser = Process.Start(edge, "--no-first-run --no-default-browser-check --start-maximized --user-data-dir=\"" + Path.Combine(_out, "edge") + "\" \"" + new Uri(page).AbsoluteUri + "\"");
                WaitFor(() => Sys.ForegroundTitle.Contains("HacKey page"), 40000, "Edge is not in front: " + Sys.ForegroundTitle);
                Thread.Sleep(3000);
                var seen = ShowUntil("Zulu button");
                LabelOf(seen, "Alpha link");
                LabelOf(seen, "Query box");
                Shot("edge");
                Choose("zulu");
                WaitFor(() => Sys.ForegroundTitle.Contains("pressed it"), 8000, "the button was not pressed: " + Sys.ForegroundTitle);
                CloseFront();
            }, false);
            Check("File Explorer: Enter on a file opens it", () =>
            {
                var folder = Path.Combine(_out, "folder");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "quokka.txt"), "opened by HacKey");
                Process.Start("explorer.exe", "\"" + folder + "\"");
                WaitFor(() => Sys.ForegroundClass == "CabinetWClass", 30000, "Explorer is not in front: " + Sys.ForegroundClass);
                Thread.Sleep(3000);
                var seen = ShowUntil("quokka");
                Expect(seen.Any(s => s.Title.StartsWith("quokka") && s.Role == Item.Openable), "not treated as a file: " + string.Join(", ", seen.Where(s => s.Title.StartsWith("quokka")).Select(s => s.Role)));
                Shot("explorer");
                Choose("quokka");
                WaitFor(() => Sys.ForegroundTitle.Contains("quokka"), 20000, "the file did not open: " + Sys.ForegroundTitle);
                Shot("opened");
                CloseFront();
            }, false);
            Check("the desktop: its icons are labelled", () =>
            {
                Sys.Press(Win, 'D');
                Thread.Sleep(2000);
                MinimiseTerminal();
                // A dialog left over from the runner's own start-up can sit on the desktop.
                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                {
                    var dialog = Sys.FindWindow("#32770", null);
                    if (dialog != IntPtr.Zero && Sys.IsWindowVisible(dialog)) Sys.PostMessage(dialog, 0x10, IntPtr.Zero, IntPtr.Zero);
                }
                Thread.Sleep(1000);
                var seen = Show();
                Shot("desktop");
                Expect(seen.Any(s => s.Role == Item.Openable), "no desktop icon labelled: " + string.Join(", ", seen.Select(s => s.Role + " " + s.Title)));
                Sys.Press(Esc);
                Sys.Press(Win, 'D');
            }, false);
        }
    }
}
