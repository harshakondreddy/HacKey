using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace HacKey.E2E
{
    /// <summary>Windows' own programs and dialogs, and what happens when the settings file is in trouble.</summary>
    internal static partial class Program
    {
        private static void MoreTests()
        {
            DamagedSettings();
            // These start system tools and end them again: throwaway machines only.
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            Start();
            _fixture.Do(() => _fixture.WindowState = System.Windows.Forms.FormWindowState.Minimized);
            RunDialog();
            // Start with, a word in the window's title, the process to end afterwards, the fewest labels it can have.
            SystemTool("Task Manager", "taskmgr.exe", "", "Task Manager", "Taskmgr", 5);
            SystemTool("Control Panel", "control.exe", "", "Control Panel", null, 8);
            SystemTool("Services", "mmc.exe", "services.msc", "Services", "mmc", 5);
            SystemTool("Registry Editor", "regedit.exe", "", "Registry Editor", "regedit", 4);
            SystemTool("a console window", "conhost.exe", "cmd.exe /k title HacKey console", "HacKey console", "cmd", 2);
            SystemTool("Paint", "mspaint.exe", "", "Paint", "mspaint", 8);
            _fixture.Do(() => _fixture.WindowState = System.Windows.Forms.FormWindowState.Normal);
        }

        private static int Own(IEnumerable<Seen> seen) { return seen.Count(s => s.Role != "TaskbarItem"); }

        private static void RunDialog()
        {
            Check("the Run dialog: labelled, and Cancel closes it", () =>
            {
                Sys.Press(Win, 'R');
                WaitFor(() => Sys.ForegroundTitle == "Run", 10000, "Run is not in front: " + Sys.ForegroundTitle);
                Thread.Sleep(1000);
                var seen = ShowUntil("Cancel");
                // OK is off while the box is empty, so it has no label; the other two buttons must.
                LabelOf(seen, "Browse...");
                Shot("run-dialog");
                Choose("cancel");
                WaitFor(() => Sys.ForegroundTitle != "Run", 8000, "Cancel was not clicked");
            }, false);
        }

        private static void SystemTool(string name, string program, string arguments, string title, string process, int fewest)
        {
            var path = Path.Combine(Environment.SystemDirectory, program);
            if (!File.Exists(path)) path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), program);
            if (!File.Exists(path)) { Say("    (" + name + " is not on this image)"); return; }
            Check(name + ": its controls are labelled", () =>
            {
                Process.Start(path, arguments);
                try
                {
                    WaitFor(() => Sys.ForegroundTitle.Contains(title), 30000, name + " is not in front: " + Sys.ForegroundTitle);
                    Thread.Sleep(4000);
                    var seen = Show();
                    for (int attempt = 0; attempt < 3 && Own(seen) < fewest; attempt++)
                    {
                        Sys.Press(Esc);
                        Thread.Sleep(2000);
                        seen = Show();
                    }
                    Say("    (" + seen.Count + " labels)");
                    Shot("tool-" + name.Replace(' ', '-'));
                    Expect(Own(seen) >= fewest, "too few: " + string.Join(", ", seen.Select(s => s.Role + " " + s.Title)));
                    Expect(seen.Select(s => s.Label).Distinct().Count() == seen.Count, "labels repeat");
                    Sys.Press(Esc);
                }
                finally
                {
                    Sys.Press(Esc);
                    if (Sys.ForegroundTitle.Contains(title)) CloseFront();
                    if (process != null)
                        foreach (var left in Process.GetProcessesByName(process)) { try { left.Kill(); left.WaitForExit(5000); } catch (Exception) { } }
                }
            }, false);
        }

        private static void DamagedSettings()
        {
            Stop();
            Check("a damaged settings file is kept aside and HacKey starts with the defaults", () =>
            {
                File.WriteAllText(_settings, "{{{ not settings");
                File.Delete(_log);
                _hackey = Process.Start(_exe, Arguments);
                WaitFor(() => ReadLog().Contains("ready"), 20000, "HacKey did not start");
                Thread.Sleep(800);
                Expect(File.Exists(_settings + ".invalid"), "the damaged file was not kept");
                Fresh();
                LabelOf(Show(), "Alpha Button");
                Sys.Press(Esc);
            }, false);
            Start(s => s.CapsLockTogglesArrows = true);
            Check("a settings file that cannot be written does not stop anything", () =>
            {
                File.SetAttributes(_settings, FileAttributes.ReadOnly);
                try
                {
                    Sys.Press(Caps);
                    Thread.Sleep(1000);
                    Expect(!_hackey.HasExited, "HacKey died");
                    Expect(!Saved().ArrowLayerEnabled, "the read-only file changed");
                    Show();
                    Choose("alpha");
                    Got("click:Alpha Button");
                }
                finally { File.SetAttributes(_settings, FileAttributes.Normal); }
            });
        }
    }
}
