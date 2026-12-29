using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using HacKey.Core;
using Microsoft.Win32;

namespace HacKey.E2E
{
    /// <summary>Settings in combination, high contrast, Windows' own Settings app and the installer.</summary>
    internal static partial class Program
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct HIGHCONTRAST { public int cbSize, dwFlags; public IntPtr scheme; }

        [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(int action, int size, ref HIGHCONTRAST value, int flags);

        private static bool SetContrast(bool on)
        {
            var value = new HIGHCONTRAST();
            value.cbSize = Marshal.SizeOf(typeof(HIGHCONTRAST));
            SystemParametersInfo(0x42, value.cbSize, ref value, 0);
            value.dwFlags = on ? value.dwFlags | 1 : value.dwFlags & ~1;
            var scheme = on ? Marshal.StringToHGlobalUni("High Contrast Black") : IntPtr.Zero;
            value.scheme = scheme;
            var done = SystemParametersInfo(0x43, value.cbSize, ref value, 3);
            Thread.Sleep(6000);
            if (on && !System.Windows.Forms.SystemInformation.HighContrast)
            {
                // Some images ignore the call without the Themes service having been asked first; try the theme file.
                Say("    (high contrast call: " + done + ", error " + Marshal.GetLastWin32Error() + ")");
                var theme = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Resources\Ease of Access Themes\hcblack.theme");
                Say("    (theme file " + (File.Exists(theme) ? "found" : "missing") + ")");
                if (File.Exists(theme)) { Process.Start(theme); Thread.Sleep(12000); Sys.Press(Alt, 0x73); Thread.Sleep(1000); }
            }
            return System.Windows.Forms.SystemInformation.HighContrast == on;
        }

        private static void ExtraTests()
        {
            Combinations();
            CapsSwitch();
            SettingsApp();
            Install();
            // Last: it changes the colours of everything.
            Contrast();
        }

        private static void Combinations()
        {
            foreach (var labelsOnly in new[] { false, true })
                foreach (var enter in new[] { false, true })
                    foreach (var continuous in new[] { false, true })
                    {
                        Start(s => { s.LabelsOnlyMode = labelsOnly; s.ReturnToClick = enter; s.ContinuousMode = continuous; });
                        Check("labels only " + labelsOnly + ", Enter to click " + enter + ", continuous " + continuous + ": two clicks", () =>
                        {
                            List<Seen> seen = Show();
                            foreach (var name in new[] { "Alpha", "Bravo" })
                            {
                                _fixture.ClearRecorded();
                                Sys.Type(labelsOnly ? LabelOf(seen, name + " Button").ToLowerInvariant() : name.ToLowerInvariant());
                                if (!labelsOnly && enter) Sys.Press(Enter);
                                Got("click:" + name + " Button");
                                if (name == "Bravo") break;
                                if (continuous)
                                {
                                    Thread.Sleep(1500);
                                    Expect(LabelsOnScreen, "continuous mode did not label again");
                                }
                                else seen = Show();
                            }
                            Thread.Sleep(800);
                            Expect(LabelsOnScreen == continuous, "labels on screen: " + LabelsOnScreen);
                        });
                    }
            foreach (var appearance in new[] { AppearanceMode.Light, AppearanceMode.Dark })
                foreach (var size in new[] { LabelSize.Small, LabelSize.Medium, LabelSize.Large })
                {
                    Start(s => { s.Appearance = appearance; s.LabelSize = size; });
                    Check(appearance + " badges, " + size + " letters", () => { Show(); Sys.Type("a"); Shot("badges-" + appearance + "-" + size); });
                }
        }

        private static void CapsSwitch()
        {
            Start(s => s.CapsLockTogglesArrows = true);
            Check("Caps Lock switches the arrow keys on and off, without capitals", () =>
            {
                _fixture.Do(() => { _fixture.Notes.Text = "ab"; _fixture.Notes.Focus(); _fixture.Notes.Select(2, 0); });
                Sys.Press(Caps);
                WaitFor(() => Saved().ArrowLayerEnabled, 3000, "not switched on");
                Shot("caps-arrows-on");
                Sys.Press(Alt, 'J');
                Sys.Type("x");
                WaitFor(() => Notes == "axb", 3000, "Alt+J did not move left: " + Notes);
                Sys.Press(Caps);
                WaitFor(() => !Saved().ArrowLayerEnabled, 3000, "not switched off");
                Expect(!System.Windows.Forms.Control.IsKeyLocked(System.Windows.Forms.Keys.CapsLock), "Caps Lock came on");
            });
        }

        private static void SettingsApp()
        {
            Start();
            _fixture.Do(() => _fixture.WindowState = System.Windows.Forms.FormWindowState.Minimized);
            Check("the Windows Settings app: its controls are labelled", () =>
            {
                Process.Start("ms-settings:display");
                WaitFor(() => Sys.ForegroundTitle.Contains("Settings"), 40000, "Settings is not in front: " + Sys.ForegroundTitle);
                Thread.Sleep(5000);
                var seen = ShowUntil("System");
                Say("    (" + seen.Count + " labels)");
                // Where everything is, to check badge placement against the screenshot.
                foreach (var line in ReadLog().Split('\n').Where(l => l.Contains("target\t") && !l.Contains("TaskbarItem"))) Say("    T " + line.Substring(line.IndexOf("target\t") + 7).TrimEnd());
                Shot("settings-app");
                Expect(!seen.Any(s => s.Role == "Row" && s.Title.Contains("(Recommended)")), "a drop-down's value has its own badge");
                Expect(seen.Count(s => s.Role != "TaskbarItem") >= 8, "too few: " + string.Join(", ", seen.Select(s => s.Title)));
                Sys.Press(Esc);
                CloseFront();
            }, false);
            _fixture.Do(() => _fixture.WindowState = System.Windows.Forms.FormWindowState.Normal);
        }

        private static void Install()
        {
            // It changes the user's own Start menu and registry: throwaway machines only.
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            Stop();
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "HacKey");
            var target = Path.Combine(folder, "HacKey.exe");
            var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "HacKey.lnk");
            Func<object> entry = () =>
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\HacKey"))
                    return key == null ? null : key.GetValue("DisplayName");
            };
            Check("install: program, Start menu entry and Installed apps entry", () =>
            {
                Expect(Process.Start(_exe, "--install --quiet").WaitForExit(30000), "the installer did not finish");
                Expect(File.Exists(target), "no " + target);
                Expect(File.Exists(shortcut), "no Start menu shortcut");
                Expect(entry() != null, "not under Installed apps");
            }, false);
            Check("uninstall while running: it quits and leaves nothing but settings", () =>
            {
                var running = Process.Start(target, Arguments);
                WaitFor(() => ReadLog().Contains("ready"), 20000, "the installed copy did not start");
                Expect(Process.Start(target, "--uninstall --quiet").WaitForExit(30000), "the uninstaller did not finish");
                Expect(running.WaitForExit(10000), "the running copy stayed");
                WaitFor(() => !Directory.Exists(folder), 20000, "the program folder is still there");
                Expect(!File.Exists(shortcut), "the shortcut is still there");
                Expect(entry() == null, "still under Installed apps");
                Expect(RunValue() == null, "still starts at login");
            }, false);
        }

        private static void Contrast()
        {
            try
            {
                if (!SetContrast(true)) { Say("NOT TESTED high contrast: the runner would not switch it on"); return; }
                Start();
                Check("high contrast: labels and click", () => { Show(); Sys.Type("alp"); Shot("high-contrast"); Sys.Press(Enter); Got("click:Alpha Button"); });
                Check("high contrast: the panel", () => { OpenPanel(); Shot("high-contrast-panel"); Sys.Press(Esc); }, false);
            }
            finally { SetContrast(false); }
        }
    }
}
