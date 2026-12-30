using System.Security.Principal;
using System.Security.AccessControl;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using HacKey.Core;

namespace HacKey
{
    internal static class Program
    {
        /// <summary>The icon at the size asked for: the one taken from the program file is 32 pixels, blurred when shrunk.</summary>
        public static System.Drawing.Icon AppIcon(System.Drawing.Size size)
        {
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("HacKey.ico"))
                return new System.Drawing.Icon(stream, size);
        }

        public static string Version
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        private static string Option(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        // A copy running as administrator would otherwise lock out the same user's ordinary copy, which must
        // still be able to tell it to show its panel or to quit.
        private static Mutex OwnMutex(string name, out bool created)
        {
            var security = new MutexSecurity();
            security.AddAccessRule(new MutexAccessRule(WindowsIdentity.GetCurrent().User, MutexRights.FullControl, AccessControlType.Allow));
            return new Mutex(true, name, out created, security);
        }

        private static EventWaitHandle OwnEvent(string name)
        {
            var security = new EventWaitHandleSecurity();
            security.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            bool created;
            return new EventWaitHandle(false, EventResetMode.AutoReset, name, out created, security);
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Log.Path = Option(args, "--log");
            var settingsPath = Option(args, "--settings")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HacKey", "settings.json");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Log.Line("error: " + e.Exception);

            var dump = Option(args, "--dump-targets");
            if (dump != null) return Diagnostics.Dump(dump);
            var panel = Option(args, "--render-panel");
            if (panel != null) return Diagnostics.RenderPanel(panel, settingsPath);
            var labels = Option(args, "--render-labels");
            if (labels != null) return Diagnostics.RenderLabels(labels, args.Contains("--dark"));

            if (args.Contains("--uninstall")) return Installer.Uninstall(args.Contains("--quiet"));
            if (args.Contains("--install"))
            {
                Installer.AskRunningCopyToQuit();
                var problem = Installer.Install();
                if (problem != null) { Log.Line("install failed: " + problem); return 1; }
                if (!args.Contains("--quiet")) System.Diagnostics.Process.Start(Installer.Target);
                return 0;
            }

            // The same program under the name "setup": opening it offers to install.
            if (args.Length == 0 && !Installer.RunningInstalled
                && Path.GetFileNameWithoutExtension(Application.ExecutablePath).IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0)
                return Installer.Setup();

            // One copy per user session; a second start opens the first one's panel.
            bool first;
            using (var mutex = OwnMutex(@"Local\HacKey", out first))
            using (var show = OwnEvent(@"Local\HacKey.show"))
            using (var quit = OwnEvent(@"Local\HacKey.quit"))
            {
                if (args.Contains("--after-update") || args.Contains("--restart"))
                    first = first || Wait(mutex);
                if (!first)
                {
                    // Started by the user, so this copy may bring a window forward; hand that right to the first one.
                    Native.AllowSetForegroundWindow(-1);
                    show.Set();
                    // The permission ends with this process: stay until the panel has had time to take it.
                    Thread.Sleep(1500);
                    return 0;
                }
                Updater.CleanUp();
                Installer.Refresh();
                using (var app = new App(settingsPath, args))
                {
                    if (app.Relaunched) return 0;
                    var waiter = ThreadPool.RegisterWaitForSingleObject(show, (s, t) => app.ShowPanel(), null, -1, false);
                    var stop = ThreadPool.RegisterWaitForSingleObject(quit, (s, t) => app.AskToQuit(), null, -1, false);
                    Application.Run(app);
                    stop.Unregister(null);
                    waiter.Unregister(null);
                }
                mutex.ReleaseMutex();
            }
            return 0;
        }

        private static bool Wait(Mutex mutex)
        {
            try { return mutex.WaitOne(10000); }
            catch (AbandonedMutexException) { return true; }
        }
    }

    /// <summary>The notification-area icon, its panel and menu.</summary>
    internal sealed class App : ApplicationContext
    {
        private readonly Controller _controller;
        private readonly Panel _panel;
        private readonly NotifyIcon _tray;
        private readonly string[] _args;
        private bool _updating;
        public bool Relaunched { get; private set; }

        public App(string settingsPath, string[] args)
        {
            _args = args;
            _controller = new Controller(settingsPath);
            // Asked for administrator: start again elevated, but never on its own at sign-in. Saying no in the
            // Windows prompt carries on as usual.
            if (_controller.Settings.RunAsAdmin && !Windows10.Elevated && Windows10.CanElevate
                && !args.Contains("--restart") && !args.Contains(Windows10.AtLogin) && Restart(true))
            {
                Relaunched = true;
                return;
            }
            _panel = new Panel(_controller) { CheckForUpdates = CheckForUpdates, Quit = Quit, RestartForAdmin = RestartForAdmin };
            var handle = _panel.Handle; // ShowPanel is called from another thread
            var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false, Font = new System.Drawing.Font(Theme.TextFont, 9f), Padding = new Padding(1, 4, 1, 4) };
            menu.HandleCreated += (s, e) => Theme.RoundWindow(menu.Handle);
            // Coloured as it opens: the appearance may have changed since last time.
            menu.Opening += (s, e) =>
            {
                var appearance = _controller.Settings.Appearance;
                menu.Renderer = new MenuLook(new Theme(appearance == HacKey.Core.AppearanceMode.Dark
                    || appearance == HacKey.Core.AppearanceMode.System && Windows10.DarkTheme));
            };
            menu.Items.Add("Settings", null, (s, e) => _panel.Toggle());
            menu.Items[menu.Items.Count - 1].Padding = new Padding(8, 5, 8, 5);
            menu.Items.Add("Check for Updates", null, (s, e) => CheckForUpdates());
            menu.Items[menu.Items.Count - 1].Padding = new Padding(8, 5, 8, 5);
            menu.Items.Add("Quit HacKey", null, (s, e) => Quit());
            menu.Items[menu.Items.Count - 1].Padding = new Padding(8, 5, 8, 5);
            _tray = new NotifyIcon { Icon = Program.AppIcon(SystemInformation.SmallIconSize), Text = "HacKey", Visible = true, ContextMenuStrip = menu };
            // As administrator, Explorer's "the taskbar is new" would be blocked, and the icon lost with it.
            Native.ChangeWindowMessageFilter(Native.RegisterWindowMessage("TaskbarCreated"), 1);
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) _panel.ToggleFromTray(); };
            // A task from an earlier build still starts HacKey elevated: make it an ordinary startup entry.
            if (Windows10.Elevated)
                System.Threading.Tasks.Task.Run(() => { if (Windows10.HasElevatedTask) Windows10.SetOpensAtLogin(true); });
            _controller.Start();
            if (Environment.GetCommandLineArgs().Contains("--welcome")) _panel.BeginInvoke((Action)(() => { if (!_panel.Visible) _panel.Toggle(); }));
            // No permission to ask for on Windows: say once that HacKey is here, instead of a silent icon.
            if (!_controller.Settings.WelcomeShown)
            {
                _tray.ShowBalloonTip(8000, "HacKey is running", "Press " + _controller.Settings.ClickPrimary.Display + " to label what you can click. Settings are on this icon.", ToolTipIcon.Info);
                _controller.Change(s => s.WelcomeShown = true);
            }
        }

        public void ShowPanel()
        {
            _panel.BeginInvoke((Action)(() => { if (!_panel.Visible) _panel.Toggle(); }));
        }

        public void AskToQuit() { _panel.BeginInvoke((Action)Quit); }

        private bool Restart(bool elevated)
        {
            var keep = string.Join(" ", _args.Where(a => a != "--restart" && a != "--after-update").Select(a => "\"" + a + "\""));
            try
            {
                if (elevated) Process.Start(new ProcessStartInfo(Application.ExecutablePath, keep + " --restart") { Verb = "runas", UseShellExecute = true });
                // Explorer starts it without our administrator rights.
                else Process.Start("explorer.exe", "\"" + Application.ExecutablePath + "\"");
                return true;
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                Log.Line("restart refused: " + error.Message);
                return false;
            }
        }

        private void RestartForAdmin()
        {
            var wanted = _controller.Settings.RunAsAdmin;
            if (wanted == Windows10.Elevated) return;
            if (!wanted)
            {
                _tray.ShowBalloonTip(5000, "HacKey", "Quit and open HacKey again to run without administrator rights.", ToolTipIcon.Info);
                return;
            }
            if (!Windows10.CanElevate)
            {
                _tray.ShowBalloonTip(8000, "HacKey", "Only an administrator account can run HacKey as administrator.", ToolTipIcon.Info);
                _controller.Change(s => s.RunAsAdmin = false);
                return;
            }
            if (Restart(true)) Quit();
            else _controller.Change(s => s.RunAsAdmin = false);
        }

        private async void CheckForUpdates()
        {
            if (_updating) return;
            _updating = true;
            _tray.Text = "HacKey: checking for updates";
            try
            {
                var release = await Updater.Check();
                if (release == null) MessageBox.Show("Version " + Program.Version + " is the newest.", "HacKey is up to date");
                else await Updater.Install(release, Quit);
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "Could not update HacKey");
            }
            finally
            {
                _updating = false;
                _tray.Text = "HacKey";
            }
        }

        private void Quit()
        {
            _tray.Visible = false;
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_tray != null) _tray.Dispose();
                _controller.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Diagnostics
    {
        /// <summary>Writes what a scan finds in the window in front.</summary>
        public static int Dump(string path)
        {
            var scanner = new Scanner();
            var lines = new List<string>();
            var done = new ManualResetEvent(false);
            scanner.Post(() =>
            {
                try
                {
                    var watch = Stopwatch.StartNew();
                    int windows;
                    var targets = scanner.Scan(676, false, out windows);
                    lines.Add("front: " + Native.ProgramOf(Native.GetForegroundWindow()) + " " + Native.ClassOf(Native.GetForegroundWindow()));
                    lines.AddRange(targets.Select(t => t.Label + "\t" + t.Spot.Role + "\t'" + t.Spot.Title + "'\t[" + t.Spot.Frame + "]"));
                    lines.Add(targets.Count + " targets, " + windows + " windows, " + watch.ElapsedMilliseconds + "ms");
                }
                catch (Exception error) { lines.Add(error.ToString()); }
                done.Set();
            });
            done.WaitOne(30000);
            File.WriteAllLines(path, lines);
            return 0;
        }

        /// <summary>Draws the panel to a PNG, to check its layout.</summary>
        public static int RenderPanel(string path, string settingsPath)
        {
            using (var controller = new Controller(settingsPath))
            using (var panel = new Panel(controller) { CheckForUpdates = () => { }, Quit = () => { } })
            {
                panel.Location = new System.Drawing.Point(0, 0);
                panel.Size = new Size(376, 1800);
                panel.Rebuild();
                panel.Show();
                Application.DoEvents();
                int height = panel.Controls[0].Controls.Cast<Control>().Max(c => c.Bottom) + 14;
                panel.Size = new Size(panel.Width, height);
                Application.DoEvents();
                using (var bitmap = new Bitmap(panel.Width, panel.Height))
                {
                    panel.DrawToBitmap(bitmap, new Rectangle(0, 0, panel.Width, panel.Height));
                    bitmap.Save(path, ImageFormat.Png);
                }
            }
            return 0;
        }

        /// <summary>Draws the real badges over a mock window.</summary>
        public static int RenderLabels(string path, bool dark)
        {
            var names = new[] { "Back", "Forward", "Reload", "Search", "Downloads", "Documents", "Desktop", "Pictures" };
            var frames = new[]
            {
                new Core.Rect(24, 40, 100, 28), new Core.Rect(132, 40, 100, 28), new Core.Rect(240, 40, 100, 28), new Core.Rect(360, 40, 370, 28),
                new Core.Rect(24, 100, 190, 30), new Core.Rect(24, 136, 190, 30), new Core.Rect(24, 172, 190, 30), new Core.Rect(24, 208, 190, 30),
            };
            var labels = Labels.Letters(names.Length);
            var badges = names.Select((n, i) => new Badge { Label = labels[i], Role = "Button", Frame = frames[i], Focused = i == 4 }).ToList();
            using (var bitmap = new Bitmap(760, 340))
            using (var g = Graphics.FromImage(bitmap))
            using (var font = Painter.BadgeFont(14, 1))
            using (var pill = Painter.PillFont(1))
            using (var plain = new Font("Segoe UI", 12, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(dark ? Color.FromArgb(40, 40, 40) : Color.FromArgb(247, 247, 247));
                for (int i = 0; i < names.Length; i++)
                {
                    var f = frames[i];
                    using (var box = new SolidBrush(dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(224, 224, 224)))
                        g.FillRectangle(box, (float)f.X, (float)f.Y, (float)f.Width, (float)f.Height);
                    using (var ink = new SolidBrush(dark ? Color.Gainsboro : Color.FromArgb(40, 40, 40)))
                        g.DrawString(names[i], plain, ink, (float)f.X + 30, (float)f.MidY - 8);
                }
                var rects = Painter.Layout(g, font, badges, new Core.Rect(0, 0, 760, 340), 1);
                Painter.Ring(g, new RectangleF((float)frames[4].X - 2, (float)frames[4].Y - 2, (float)frames[4].Width + 4, (float)frames[4].Height + 4), 1);
                for (int i = 0; i < badges.Count; i++)
                    Painter.Draw(g, font, badges[i], new RectangleF((float)rects[i].X, (float)rects[i].Y, (float)rects[i].Width, (float)rects[i].Height), dark, 1);
                Painter.Pill(g, pill, "downl", Painter.PillRect(g, pill, "downl", new SizeF(760, 390), 1), dark, 1);
                bitmap.Save(path, ImageFormat.Png);
            }
            return 0;
        }
    }
}
