using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using HacKey.Core;
using Microsoft.Win32;

namespace HacKey.E2E
{
    /// <summary>The Mac stress run (Tests/stress), and the setups a runner does not start with.</summary>
    internal static partial class Program
    {
        private static bool LabelsOnScreen
        {
            get
            {
                var window = Sys.FindWindow(null, "HacKey overlay");
                return window != IntPtr.Zero && Sys.IsWindowVisible(window);
            }
        }

        private static void ClickAlpha()
        {
            Show();
            Choose("alpha");
            Got("click:Alpha Button");
        }

        private static void StressTests()
        {
            Start();
            Check("a full-screen window is labelled and clicked", () =>
            {
                _fixture.Do(() => { _fixture.FormBorderStyle = FormBorderStyle.None; _fixture.Bounds = Screen.PrimaryScreen.Bounds; });
                try
                {
                    Thread.Sleep(1000);
                    Show();
                    Shot("fullscreen");
                    Choose("alpha");
                    Got("click:Alpha Button");
                }
                finally { _fixture.Do(() => { _fixture.FormBorderStyle = FormBorderStyle.Sizable; _fixture.Bounds = new Rectangle(40, 30, 760, 560); }); }
            });

            Check("a menu taller than its window: every item gets a label", () =>
            {
                var names = new[] { "alfa", "bravo", "delta", "echo", "golf", "hotel", "india", "kilo", "lima", "mike", "oscar", "papa", "romeo", "sierra", "tango", "quokka" };
                ContextMenu old = null;
                _fixture.Do(() =>
                {
                    old = _fixture.Menued.ContextMenu;
                    _fixture.Menued.ContextMenu = new ContextMenu(names.Select(n => new MenuItem(n, (s, e) => _fixture.Record("tall:" + n))).ToArray());
                    _fixture.Height = 180;
                });
                try
                {
                    Show();
                    Choose("delta menu", Shift);
                    WaitFor(() => Sys.IsWindowVisible(Sys.FindWindow("#32768", null)), 10000, "no menu opened");
                    Thread.Sleep(300);
                    var items = Show();
                    Shot("tall-menu");
                    foreach (var n in names) LabelOf(items, n);
                    Choose("quokka");
                    Got("tall:quokka");
                }
                finally { _fixture.Do(() => { _fixture.Menued.ContextMenu = old; _fixture.Height = 560; }); }
            });

            Check("three hundred buttons: capped, two-letter labels, quick", () =>
            {
                Form many = null;
                var clicked = "";
                _fixture.Do(() =>
                {
                    many = new Form { Text = "HacKey Many", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(0, 0, 1000, 700) };
                    for (int i = 0; i < 300; i++)
                    {
                        var button = new Button { Text = "item " + i, Bounds = new Rectangle(i % 12 * 80, i / 12 * 26, 78, 24) };
                        button.Click += (s, e) => clicked = ((Button)s).Text;
                        many.Controls.Add(button);
                    }
                    many.Show();
                    many.Activate();
                });
                try
                {
                    Thread.Sleep(1500);
                    var watch = Stopwatch.StartNew();
                    var seen = Show();
                    var took = watch.ElapsedMilliseconds;
                    Say("    (scan of 300 buttons: " + took + "ms including the key press and settle)");
                    Shot("many");
                    // As on the Mac, the cap of 160 is for the program itself; the taskbar comes on top.
                    var own = seen.Count(s => s.Role != "TaskbarItem");
                    Expect(own > 100 && own <= 160, own + " labels in the window, " + seen.Count + " in all");
                    Expect(seen.Select(s => s.Label).Distinct().Count() == seen.Count, "labels repeat");
                    var target = seen.First(s => s.Title == "item 37");
                    Sys.Type(target.Label);
                    Sys.Press(Enter);
                    WaitFor(() => clicked == "item 37", 5000, "clicked '" + clicked + "'");
                    Expect(took < 8000, "took " + took + "ms");
                }
                finally { _fixture.Do(() => many.Dispose()); }
            });

            Check("150 rapid toggles, junk keys and mode switches, then it still works", () =>
            {
                Action<int[]> quick = keys =>
                {
                    foreach (var k in keys) Sys.Quick(k, true);
                    foreach (var k in keys.Reverse()) Sys.Quick(k, false);
                };
                var process = _hackey;
                Action hammer = () =>
                {
                    for (int i = 0; i < 150; i++)
                    {
                        quick(new[] { Ctrl, Shift, (int)'K' });
                        Thread.Sleep(5);
                        if (i % 3 == 0) quick(new[] { Ctrl, Shift, (int)'J' });
                        if (i % 5 == 0) quick(new[] { 'A' + i % 26 });
                        if (i % 7 == 0) quick(new[] { Enter });
                    }
                    Thread.Sleep(1500);
                    Sys.Press(Esc);
                    Thread.Sleep(1000);
                    Sys.Press(Esc);
                    Thread.Sleep(1000);
                };
                hammer();
                // Measured after one warm-up round, so only growth that repeats counts as a leak.
                process.Refresh();
                int handles = process.HandleCount;
                long gdi = Sys.GetGuiResources(process.Handle, 0), user = Sys.GetGuiResources(process.Handle, 1);
                long memory = process.PrivateMemorySize64;
                hammer();
                process.Refresh();
                Expect(!process.HasExited, "HacKey exited");
                var growth = "handles " + handles + " -> " + process.HandleCount + ", GDI " + gdi + " -> " + Sys.GetGuiResources(process.Handle, 0)
                    + ", USER " + user + " -> " + Sys.GetGuiResources(process.Handle, 1) + ", private MB " + (memory >> 20) + " -> " + (process.PrivateMemorySize64 >> 20);
                Say("    (" + growth + ")");
                Expect(!LabelsOnScreen, "labels left on screen");
                foreach (var vk in new[] { Ctrl, Shift, Alt, Win })
                    Expect((Sys.GetAsyncKeyState(vk) & 0x8000) == 0, "key " + vk + " is down");
                Expect(Sys.GetGuiResources(process.Handle, 0) - gdi < 100 && Sys.GetGuiResources(process.Handle, 1) - user < 100
                    && process.HandleCount - handles < 300 && process.PrivateMemorySize64 - memory < 80L << 20, "leak: " + growth);
                Fresh();
                ClickAlpha();
            });

            Check("forty clicks in a row all land", () =>
            {
                int interrupted = 0;
                for (int i = 0; i < 40; i++)
                {
                    int strays = _straysClosed;
                    try
                    {
                        _fixture.ClearRecorded();
                        Show();
                        Choose(i % 2 == 0 ? "alpha" : "bravo");
                        Got(i % 2 == 0 ? "click:Alpha Button" : "click:Bravo Button");
                    }
                    catch (Exception)
                    {
                        // Too long a run for the ARM runner's popup to miss. Redo only a click it demonstrably hit.
                        Thread.Sleep(1500);
                        if (strays == _straysClosed || ++interrupted > 3) throw;
                        Say("    (click " + (i + 1) + " redone: the runner's window interrupted it)");
                        Fresh();
                        i--;
                    }
                }
            });

            Check("record four modifiers, three keys in any order; refuse what clashes", () =>
            {
                Action<int[], bool> record = (keys, accepted) =>
                {
                    Fresh();
                    OpenPanel();
                    var before = Saved().ClickPrimary.Display;
                    Use("Shortcut: *");
                    Sys.Press(keys);
                    Thread.Sleep(1000);
                    var after = Saved().ClickPrimary.Display;
                    if (accepted) Expect(after != before, "not recorded: " + string.Join(",", keys));
                    else
                    {
                        Expect(after == before, "accepted " + after);
                        Sys.Press(Esc);
                        Thread.Sleep(300);
                    }
                    Sys.Press(Esc);
                    Thread.Sleep(500);
                };
                Start();
                record(new[] { Ctrl, Alt, Shift, 'K' }, true);
                Expect(Saved().ClickPrimary.Display == "Ctrl+Alt+Shift+K", Saved().ClickPrimary.Display);
                record(new[] { Ctrl, Alt, 'K', 'J', 'L' }, true);
                Expect(Saved().ClickPrimary.Extra.Count() == 2, Saved().ClickPrimary.Display);
                Fresh();
                Scanned(() => Sys.Press(Ctrl, Alt, 'L', 'J', 'K'));
                Choose("alpha");
                Got("click:Alpha Button");
                record(new[] { Ctrl, Shift, 'K', 'J' }, false);
                record(new[] { Ctrl, 'C' }, false);
                record(new[] { Shift, 'K' }, false);
                record(new[] { Ctrl, Shift, 'J' }, false);
                record(new[] { Ctrl, Alt, 'A', 'S', 'D', 'F' }, false);
            }, false);
        }

        // ---- the notification area ----

        private static AutomationElement TrayIcon()
        {
            Func<string, AutomationElement> look = cls =>
            {
                var window = Sys.FindWindow(cls, null);
                // A closed overflow flyout still reports where its icons were.
                if (window == IntPtr.Zero || !Sys.IsWindowVisible(window)) return null;
                return AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
                    .FirstOrDefault(e => e.Current.Name.Trim() == "HacKey" && !e.Current.IsOffscreen && e.Current.BoundingRectangle.Width < 80);
            };
            var icon = look("Shell_TrayWnd") ?? look("TopLevelWindowForOverflowXamlIsland") ?? look("NotifyIconOverflowWindow");
            if (icon != null) return icon;
            var chevron = AutomationElement.FromHandle(Sys.FindWindow("Shell_TrayWnd", null)).FindAll(TreeScope.Descendants, Condition.TrueCondition)
                .Cast<AutomationElement>().FirstOrDefault(e => e.Current.Name.StartsWith("Show Hidden") || e.Current.Name == "Notification Chevron");
            if (chevron == null) return null;
            var r = chevron.Current.BoundingRectangle;
            Sys.Click((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
            Thread.Sleep(1500);
            return look("TopLevelWindowForOverflowXamlIsland") ?? look("NotifyIconOverflowWindow") ?? look("Shell_TrayWnd");
        }

        /// <summary>Takes the icon out of the hidden-icons flyout, where a second click cannot be tried.</summary>
        private static void KeepIconOnTaskbar()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            using (var explorer = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer"))
                explorer.SetValue("EnableAutoTray", 0, RegistryValueKind.DWord);
            using (var icons = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", true))
                if (icons != null)
                    foreach (var name in icons.GetSubKeyNames())
                        using (var icon = icons.OpenSubKey(name, true))
                            if (((icon.GetValue("ExecutablePath") as string) ?? "").EndsWith("HacKey.exe", StringComparison.OrdinalIgnoreCase))
                                icon.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
            IntPtr result;
            SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "TraySettings", 2, 3000, out result);
            Start();
            Thread.Sleep(2000);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, string lParam, int flags, int timeout, out IntPtr result);

        private static void TrayTests()
        {
            Start();
            // Ends the whole desktop shell: only ever on a throwaway runner. The ARM image does not recover from
            // it: afterwards no window of any later step can be brought forward.
            if (Environment.GetEnvironmentVariable("RUNNER_ARCH") == "ARM64")
                Say("NOT TESTED an Explorer restart: the ARM runner's desktop does not come back usable");
            else if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                Check("after Explorer restarts: the icon is back, and the taskbar is labelled again", () =>
                {
                    var old = Process.GetProcessesByName("explorer").Select(p => p.Id).ToArray();
                    foreach (var shell in Process.GetProcessesByName("explorer")) { shell.Kill(); shell.WaitForExit(5000); }
                    Func<bool> taskbar = () => Sys.FindWindow("Shell_TrayWnd", null) != IntPtr.Zero && Process.GetProcessesByName("explorer").Any(p => !old.Contains(p.Id));
                    var watch = Stopwatch.StartNew();
                    while (!taskbar() && watch.ElapsedMilliseconds < 10000) Thread.Sleep(500);
                    if (!taskbar()) Process.Start("explorer.exe");
                    WaitFor(taskbar, 30000, "Explorer did not come back");
                    Thread.Sleep(6000);
                    Fresh();
                    Expect(Show().Any(s => s.Role == "TaskbarItem"), "the new taskbar has no labels");
                    Sys.Press(Esc);
                    Thread.Sleep(500);
                    Fresh();
                    Expect(TrayIcon() != null, "the HacKey icon did not come back");
                    Sys.Press(Esc);
                }, false);
            KeepIconOnTaskbar();
            Check("the tray icon: click opens the panel, right-click shows the menu, Quit quits", () =>
            {
                var icon = TrayIcon();
                Expect(icon != null, "no HacKey icon in the notification area");
                var r = icon.Current.BoundingRectangle;
                Sys.Click((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
                WaitFor(() => { var w = Sys.FindWindow(null, "HacKey"); return w != IntPtr.Zero && Sys.IsWindowVisible(w); }, 8000, "a click did not open the panel");
                Shot("tray-panel");
                // The same icon again closes it, and it stays closed.
                // Only for an icon on the taskbar itself: the panel lies over the hidden-icons flyout.
                if (r.Y >= System.Windows.Forms.Screen.PrimaryScreen.WorkingArea.Bottom)
                {
                    Sys.Click((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
                    Thread.Sleep(1200);
                    var again = Sys.FindWindow(null, "HacKey");
                    Expect(again == IntPtr.Zero || !Sys.IsWindowVisible(again), "a second click reopened the panel");
                    Say("    (second click on the taskbar icon closed the panel)");
                }
                else Say("NOT TESTED second click on the tray icon: it is in the hidden-icons flyout");
                Sys.Press(Esc);
                Thread.Sleep(1000);
                // Dismiss an overflow flyout left open, or it closes just as the right-click arrives.
                var bounds = _fixture.On(() => _fixture.Bounds);
                Sys.Click(bounds.X + 300, bounds.Y + 10);
                Thread.Sleep(1500);
                icon = TrayIcon();
                r = icon.Current.BoundingRectangle;
                Sys.RightClick((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
                Thread.Sleep(1500);
                Shot("tray-menu");
                Func<string, AutomationElement> item = name => AutomationElement.RootElement
                    .FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>()
                    .Where(w => w.Current.ProcessId == _hackey.Id)
                    .SelectMany(w => w.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>())
                    .FirstOrDefault(e => e.Current.Name == name);
                Expect(item("Settings") != null && item("Check for Updates") != null, "the menu is missing entries");
                var quit = item("Quit HacKey");
                Expect(quit != null, "no Quit entry");
                var q = quit.Current.BoundingRectangle;
                Sys.Click((int)(q.X + q.Width / 2), (int)(q.Y + q.Height / 2));
                Expect(_hackey.WaitForExit(8000), "HacKey did not quit");
            });
        }

        // ---- other resolutions and display scaling ----

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string deviceName;
            public short specVersion, driverVersion, size, driverExtra;
            public int fields, x, y, orientation, fixedOutput;
            public short color, duplex, yResolution, ttOption, collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string formName;
            public short logPixels;
            public int bitsPerPel, width, height, flags, frequency, icmMethod, icmIntent, mediaType, dither, reserved1, reserved2, panningWidth, panningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE devmode);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettings(ref DEVMODE devmode, int flags);
        [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, int param, IntPtr value, uint winIni);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, int flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        private static int Dpi()
        {
            uint x, y;
            GetDpiForMonitor(MonitorFromPoint(new System.Drawing.Point(1, 1), 1), 0, out x, out y);
            return (int)x;
        }

        private static bool SetResolution(int width, int height)
        {
            var mode = new DEVMODE { size = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            if (!EnumDisplaySettings(null, -1, ref mode)) return false;
            mode.width = width;
            mode.height = height;
            mode.fields = 0x80000 | 0x100000;
            var result = ChangeDisplaySettings(ref mode, 0);
            Thread.Sleep(3000);
            return result == 0;
        }

        private static void DisplayTests()
        {
            Expect(SetResolution(1920, 1080), "the runner refused 1920x1080");
            Start();
            Check("1920x1080: labels and click", () => { Show(); Shot("1080p"); Choose("alpha"); Got("click:Alpha Button"); });
            // Undocumented but long-standing: what the Settings app calls "Scale". Steps relative to the recommended value.
            for (int step = 1; step <= 3; step++)
            {
                SystemParametersInfo(0x009F, step, IntPtr.Zero, 1);
                Thread.Sleep(4000);
                var percent = Dpi() * 100 / 96;
                if (percent == 100) { Say("NOT TESTED scaling: the runner stayed at 100%"); break; }
                // Running through the change, as when someone moves the slider.
                Check(percent + "% scaling, changed while running: the click lands", () => { Show(); Shot("scale-" + percent + "-live"); Choose("bravo"); Got("click:Bravo Button"); });
                Start(s => s.LabelSize = LabelSize.Large);
                Check(percent + "% scaling, started there: the click lands", () => { Show(); Shot("scale-" + percent); Choose("alpha"); Got("click:Alpha Button"); });
                Check(percent + "% scaling: the panel", () => { OpenPanel(); Shot("scale-" + percent + "-panel"); Sys.Press(Esc); }, false);
                Start(s => s.Appearance = AppearanceMode.Dark);
                Check(percent + "% scaling: the dark panel and labels", () => { OpenPanel(); Shot("scale-" + percent + "-panel-dark"); Sys.Press(Esc); Fresh(); Show(); Shot("scale-" + percent + "-dark"); Choose("alpha"); }, false);
            }
            SystemParametersInfo(0x009F, 0, IntPtr.Zero, 1);
            Thread.Sleep(3000);
        }

        private static void MonitorTests()
        {
            if (Screen.AllScreens.Length < 2) { Say("NOT TESTED second display: the runner has only one"); return; }
            var second = Screen.AllScreens.First(s => !s.Primary);
            Say("    (displays: " + string.Join(" ", Screen.AllScreens.Select(s => s.Bounds.ToString())) + ")");
            Start();
            Check("a window on the second display is labelled and clicked", () =>
            {
                _fixture.Do(() => _fixture.Location = new System.Drawing.Point(second.Bounds.X + 40, second.Bounds.Y + 40));
                try
                {
                    Thread.Sleep(1000);
                    Fresh();
                    Show();
                    Shot("second-display");
                    Choose("alpha");
                    Got("click:Alpha Button");
                }
                finally { _fixture.Do(() => _fixture.Location = new System.Drawing.Point(40, 30)); }
            }, false);
        }

        // ---- other keyboard layouts ----

        private static void LayoutTests()
        {
            var names = new Dictionary<string, string> { { "00000407", "German" }, { "0000040c", "French" }, { "00000419", "Russian" } };
            var us = Sys.LoadKeyboardLayout("00000409", 0);
            foreach (var pair in names)
            {
                var layout = Sys.LoadKeyboardLayout(pair.Key, 1);
                var name = pair.Value;
                Action use = () =>
                {
                    Sys.PostMessage(_fixture.On(() => _fixture.Handle), 0x50, IntPtr.Zero, layout);
                    WaitFor(() => _fixture.On(() => Sys.GetKeyboardLayout(0)) == layout, 5000, name + " layout did not take");
                };
                Start();
                Check(name + " layout: labels and names still pick", () => { use(); Show(); Shot("layout-" + name); Choose("bravo"); Got("click:Bravo Button"); });
                Start(s => s.TypingScrollEnabled = true);
                Check(name + " layout: the two keys right of L still scroll with Alt", () =>
                {
                    use();
                    _fixture.Do(() => { _fixture.Long.Select(0, 0); _fixture.Long.ScrollToCaret(); });
                    Point(_fixture.Long);
                    Sys.Down(Alt);
                    Sys.TapScan(0x28, layout);
                    Sys.TapScan(0x28, layout);
                    Sys.Up(Alt);
                    WaitFor(() => _fixture.TopLine > 0, 3000, "did not scroll down");
                    int down = _fixture.TopLine;
                    Sys.Down(Alt);
                    Sys.TapScan(0x27, layout);
                    Sys.Up(Alt);
                    WaitFor(() => _fixture.TopLine < down, 3000, "did not scroll up");
                });
            }
            var german = Sys.LoadKeyboardLayout("00000407", 1);
            Start(s => s.OptionTapClick = true);
            Check("German layout: AltGr types @ and is not a tap", () =>
            {
                Sys.PostMessage(_fixture.On(() => _fixture.Handle), 0x50, IntPtr.Zero, german);
                Thread.Sleep(500);
                ClickOn(_fixture.Notes);
                NoScan(() => Sys.Press(0xA5, 'Q'));
                WaitFor(() => Notes == "@", 3000, "text box holds '" + Notes + "'");
                NoScan(() => Sys.Press(0xA5));
            });
            Sys.PostMessage(_fixture.On(() => _fixture.Handle), 0x50, IntPtr.Zero, us);
        }

        // ---- real programs ----

        private static void ThirdPartyTests()
        {
            Start();
            _fixture.Do(() => _fixture.WindowState = FormWindowState.Minimized);
            var files = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var document = Path.Combine(_out, "quokka-notes.txt");
            File.WriteAllText(document, "HacKey third-party check\r\n");
            App("Notepad", new[] { Path.Combine(Environment.SystemDirectory, "notepad.exe") }, "\"" + document + "\"", "quokka-notes", "File");
            App("Notepad++", new[] { Path.Combine(files, @"Notepad++\notepad++.exe") }, "-multiInst -nosession \"" + document + "\"", "Notepad++", "File");
            App("Visual Studio Code", new[] { Path.Combine(files, @"Microsoft VS Code\Code.exe"), Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe") },
                "--user-data-dir=\"" + Path.Combine(_out, "vscode") + "\" --disable-workspace-trust --skip-welcome \"" + document + "\"", "Visual Studio Code", "Explorer");
        }

        private static void App(string name, string[] paths, string arguments, string inTitle, string expected)
        {
            var path = paths.FirstOrDefault(File.Exists);
            if (path == null) { Say("NOT TESTED " + name + ": not installed here"); return; }
            Check(name + ": its controls are labelled and one can be picked", () =>
            {
                Process.Start(path, arguments);
                WaitFor(() => Sys.ForegroundTitle.Contains(inTitle), 60000, name + " is not in front: " + Sys.ForegroundTitle);
                Thread.Sleep(8000);
                var seen = ShowUntil(expected);
                var slug = new string(name.Where(char.IsLetterOrDigit).ToArray()) + (name.EndsWith("++") ? "PlusPlus" : "");
                Shot("app-" + slug);
                Say("    (" + seen.Count + " labels in " + name + ")");
                var target = seen.First(s => s.Title.Contains(expected));
                Sys.Type(target.Label);
                Sys.Press(Enter);
                Thread.Sleep(2000);
                Shot("app-" + slug + "-picked");
                Expect(!LabelsOnScreen, "labels stayed");
                Sys.Press(Esc);
                Thread.Sleep(500);
                CloseFront();
            }, false);
        }
    }
}
