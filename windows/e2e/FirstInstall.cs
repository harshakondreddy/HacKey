using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Microsoft.Win32;

namespace HacKey.E2E
{
    /// <summary>
    /// What a person sees the first time: the downloaded setup file opened from Explorer, every window Windows
    /// or HacKey puts up on the way, the installed copy, and its removal. For a machine that never had HacKey.
    /// </summary>
    internal static partial class Program
    {
        private static readonly List<string> Prompts = new List<string>();
        private static readonly string[] Answers = { "Run anyway", "More info", "Run", "Yes", "OK" };

        private static string Installed
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "HacKey", "HacKey.exe"); }
        }

        private static List<AutomationElement> TopWindows()
        {
            return AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().ToList();
        }

        private static string Describe(AutomationElement window)
        {
            var texts = window.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
                .Select(e => e.Current.Name.Trim()).Where(n => n.Length > 0).Distinct().Take(30);
            return window.Current.Name + " [" + window.Current.ClassName + "]: " + string.Join(" | ", texts.ToArray());
        }

        private static AutomationElement Button(AutomationElement window, string name)
        {
            return window.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
                .FirstOrDefault(e => e.Current.Name.Replace("&", "") == name
                    && (e.Current.ControlType == ControlType.Button || e.Current.ControlType == ControlType.Hyperlink));
        }

        private static void Push(AutomationElement button, bool dialog)
        {
            object pattern;
            // HacKey's own message boxes are asked directly; SmartScreen is clicked, as a person would.
            if (dialog && button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) { ((InvokePattern)pattern).Invoke(); return; }
            var r = button.Current.BoundingRectangle;
            Sys.Click((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        }

        /// <summary>Answers every window that appears until <paramref name="done"/>, writing each one down.</summary>
        private static void Answer(string step, HashSet<string> known, Func<bool> done, string refuse = null)
        {
            var watch = Stopwatch.StartNew();
            var seen = new HashSet<string>();
            while (!done() && watch.ElapsedMilliseconds < 60000)
            {
                Thread.Sleep(1000);
                foreach (var window in TopWindows())
                {
                    try
                    {
                        if (known.Contains(window.Current.Name + "|" + window.Current.ClassName)) continue;
                        var answer = (refuse != null && window.Current.Name == refuse ? new[] { "Cancel" } : Answers)
                            .Select(n => Button(window, n)).FirstOrDefault(b => b != null);
                        if (answer == null) continue;
                        var description = Describe(window);
                        if (seen.Add(description))
                        {
                            Prompts.Add(step + ": " + description);
                            Say("    prompt at " + step + ": " + description);
                            Shot("prompt-" + Prompts.Count + "-" + step);
                        }
                        var pressed = answer.Current.Name;
                        Say("    pressing " + pressed);
                        Push(answer, window.Current.ClassName == "#32770");
                        Thread.Sleep(2000);
                        // SmartScreen's own "More info" and "Run anyway" come before HacKey's question.
                        // Cancel must really close it: a click on a window still appearing can be lost.
                        if (pressed == "Cancel" && !TopWindows().Any(w => w.Current.Name == refuse)) return;
                    }
                    catch (ElementNotAvailableException) { }
                }
            }
        }

        private static HashSet<string> Present()
        {
            // HacKey's own questions never count as already there: each asking is answered.
            return new HashSet<string>(TopWindows().Where(w => !w.Current.Name.EndsWith("HacKey"))
                .Select(w => w.Current.Name + "|" + w.Current.ClassName));
        }

        private static bool InstalledRunning()
        {
            return Process.GetProcessesByName("HacKey").Any(p =>
            {
                try { return string.Equals(p.MainModule.FileName, Installed, StringComparison.OrdinalIgnoreCase); }
                catch (System.ComponentModel.Win32Exception) { return false; }
                catch (InvalidOperationException) { return false; }
            });
        }

        private static bool Registered()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\HacKey")) return key != null;
        }

        private static string StartMenu
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "HacKey.lnk"); }
        }

        private static void Explorer(string path) { Process.Start("explorer.exe", "\"" + path + "\""); }

        private static void InstallTests()
        {
            var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HacKey");
            Check("a machine that never had HacKey", () => Expect(!File.Exists(Installed) && !Registered() && !File.Exists(StartMenu), "HacKey is already here"), false);
            Check("opening the setup file and saying Cancel installs nothing", () =>
            {
                var known = Present();
                Explorer(_exe);
                Answer("setup-cancel", known, () => false, "Install HacKey");
                Thread.Sleep(2000);
                Expect(Prompts.Any(p => p.Contains("Install HacKey")), "the setup never asked");
                Expect(!File.Exists(Installed) && !Registered(), "installed anyway");
            }, false);
            Check("opening the setup file installs and starts HacKey", () =>
            {
                var known = Present();
                Explorer(_exe);
                Answer("setup", known, InstalledRunning);
                Expect(InstalledRunning(), "the installed copy is not running");
                Expect(File.Exists(Installed) && File.Exists(StartMenu) && Registered(), "files, Start menu entry or Installed apps entry missing");
                WaitFor(() => { var w = Sys.FindWindow(null, "HacKey"); return w != IntPtr.Zero && Sys.IsWindowVisible(w); }, 15000, "nothing to see after installing");
                Thread.Sleep(1500);
                Shot("first-run");
                Sys.Press(Esc);
            }, false);
            Check("opening it again from the Start menu shows the panel with no further question", () =>
            {
                int before = Prompts.Count;
                Explorer(StartMenu);
                WaitFor(() => { var w = Sys.FindWindow(null, "HacKey"); return w != IntPtr.Zero && Sys.IsWindowVisible(w); }, 15000, "no panel");
                Shot("first-panel");
                Expect(Prompts.Count == before, "asked again");
                Sys.Press(Esc);
            }, false);
            Check("the shortcut works right after installing", () =>
            {
                Expect(InstalledRunning(), "the installed copy is not running");
                Fresh();
                Sys.Press(Ctrl, Shift, 'K');
                Thread.Sleep(3000);
                Shot("first-labels");
                Sys.Type("alpha");
                Sys.Press(Enter);
                Got("click:Alpha Button");
            }, false);
            Check("opening the setup file again replaces the running copy, leaving one", () =>
            {
                var before = Process.GetProcessesByName("HacKey").Select(p => p.Id).ToArray();
                var known = Present();
                Explorer(_exe);
                Answer("setup-again", known, () => InstalledRunning() && !Process.GetProcessesByName("HacKey").Any(p => before.Contains(p.Id)));
                Thread.Sleep(3000);
                Expect(InstalledRunning(), "the installed copy is not running");
                Expect(Process.GetProcessesByName("HacKey").Length == 1, Process.GetProcessesByName("HacKey").Length + " copies are running");
                Sys.Press(Esc);
            }, false);
            Check("no firewall rule was added", () =>
            {
                var ask = new ProcessStartInfo("netsh.exe", "advfirewall firewall show rule name=all verbose") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                using (var process = Process.Start(ask))
                    Expect(process.StandardOutput.ReadToEnd().IndexOf("HacKey", StringComparison.OrdinalIgnoreCase) < 0, "there is one");
            }, false);
            Check("uninstalling asks once, removes everything and keeps the settings", () =>
            {
                var known = Present();
                Process.Start(Installed, "--uninstall");
                Answer("uninstall", known, () => !Registered() && !File.Exists(Installed));
                WaitFor(() => !File.Exists(Installed) && !InstalledRunning(), 20000, "HacKey.exe is still there");
                Expect(!Registered() && !File.Exists(StartMenu), "an entry is left");
                Expect(Directory.Exists(settings), "settings were removed");
            }, false);
            File.WriteAllLines(Path.Combine(_out, "prompts.txt"), Prompts.ToArray());
        }
    }
}
