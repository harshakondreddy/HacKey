using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HacKey
{
    /// <summary>
    /// Per-user install, no administrator rights: the exe in the user's Programs folder, a Start menu entry
    /// and an entry under Installed apps. Settings stay where they are.
    /// </summary>
    internal static class Installer
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HacKey";

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Programs", "HacKey"); }
        }

        public static string Target { get { return Path.Combine(Folder, "HacKey.exe"); } }

        private static string Shortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "HacKey.lnk"); }
        }

        public static bool RunningInstalled
        {
            get { return string.Equals(Application.ExecutablePath, Target, StringComparison.OrdinalIgnoreCase); }
        }

        public static int Setup()
        {
            var newer = NewerInstalled();
            if (newer != null && MessageBox.Show("HacKey " + newer + " is installed, which is newer than this one (" + Program.Version + "). Replace it with the older one?",
                    "Install HacKey", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return 1;
            if (MessageBox.Show("Install HacKey " + Program.Version + " for your account? No administrator rights are needed.\n\n"
                    + "It lives next to the clock. Uninstall it any time from Installed apps.", "Install HacKey",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1;
            AskRunningCopyToQuit();
            var problem = Install();
            if (problem != null)
            {
                MessageBox.Show("HacKey could not be installed. " + problem, "Install HacKey", MessageBoxButtons.OK, MessageBoxIcon.Error);
                // The copy that was asked to quit comes back.
                try { if (File.Exists(Target)) Process.Start(Target); }
                catch (System.ComponentModel.Win32Exception error) { Log.Line("restart: " + error.Message); }
                return 1;
            }
            // The new icon is usually out of sight among the hidden ones: open the panel, so that pressing
            // OK visibly does something.
            Native.AllowSetForegroundWindow(-1);
            Process.Start(Target, "--welcome");
            return 0;
        }

        private static string NewerInstalled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key))
            {
                var there = key == null ? null : key.GetValue("DisplayVersion") as string;
                Version installed, mine;
                return there != null && File.Exists(Target) && Version.TryParse(there, out installed) && Version.TryParse(Program.Version, out mine) && installed > mine ? there : null;
            }
        }

        /// <summary>Returns why it failed, or null.</summary>
        public static string Install()
        {
            try
            {
                // Empty for a program started for another account without that account's surroundings: never
                // "install" next to wherever it was started from.
                if (!Path.IsPathRooted(Folder)) return "Windows did not say where this account keeps its programs.";
                Directory.CreateDirectory(Folder);
                if (!RunningInstalled)
                {
                    File.Copy(Application.ExecutablePath, Target, true);
                    // The "downloaded from the internet" mark travels with the copy, and the person has
                    // already answered for it: the installed program must not ask again.
                    Native.DeleteFile(Target + ":Zone.Identifier");
                }
                MakeShortcut();
                Register();
                Log.Line("installed to " + Target);
                // A startup entry must follow the program to where it now lives.
                using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    if (run != null && run.GetValue("HacKey") != null) run.SetValue("HacKey", Windows10.LoginCommand(Target));
                return null;
            }
            catch (Exception error)
            {
                Log.Line("install: " + error);
                return (error.InnerException ?? error).Message;
            }
        }

        private static void Register()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                key.SetValue("DisplayName", "HacKey");
                key.SetValue("DisplayVersion", Program.Version);
                key.SetValue("DisplayIcon", Target);
                key.SetValue("Publisher", "HacKey");
                key.SetValue("InstallLocation", Folder);
                key.SetValue("UninstallString", "\"" + Target + "\" --uninstall");
                key.SetValue("QuietUninstallString", "\"" + Target + "\" --uninstall --quiet");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        /// <summary>After an update the Installed apps list must show the new version.</summary>
        public static void Refresh()
        {
            if (!RunningInstalled) return;
            try { using (var key = Registry.CurrentUser.OpenSubKey(Key)) if (key == null) return; Register(); }
            catch (Exception error) { Log.Line("refresh: " + error.Message); }
        }

        private static void MakeShortcut()
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            var shell = Activator.CreateInstance(type);
            var link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Shortcut });
            var shortcut = link.GetType();
            shortcut.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Target });
            shortcut.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { "Click and scroll with the keyboard" });
            shortcut.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        public static int Uninstall(bool quiet)
        {
            if (!quiet && MessageBox.Show("Remove HacKey from this PC? Your settings are kept.", "Uninstall HacKey",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1;
            AskRunningCopyToQuit();
            // An administrator startup task takes administrator rights to remove: ask, rather than leave it behind.
            if (Windows10.SetOpensAtLogin(false) != null && !quiet)
            {
                try { Process.Start(new ProcessStartInfo("schtasks.exe", "/delete /f /tn HacKey") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }); }
                catch (System.ComponentModel.Win32Exception error) { Log.Line("startup task left: " + error.Message); }
            }
            if (File.Exists(Shortcut)) File.Delete(Shortcut);
            Registry.CurrentUser.DeleteSubKey(Key, false);
            // This process may be the installed exe: delete the files once it has gone. Only HacKey's own
            // files are named, and the folder goes only if nothing else is in it.
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + Target + "\" \"" + Target + ".old\" \"" + Target + ".new\" & rmdir \"" + Folder + "\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            return 0;
        }

        public static void AskRunningCopyToQuit()
        {
            EventWaitHandle quit;
            if (!EventWaitHandle.TryOpenExisting(@"Local\HacKey.quit", out quit)) return;
            using (quit) quit.Set();
            // Until it has really gone (its program file stays locked until then), for at most ten seconds.
            var watch = Stopwatch.StartNew();
            do
            {
                Thread.Sleep(250);
                Mutex running;
                if (!Mutex.TryOpenExisting(@"Local\HacKey", out running)) break;
                running.Dispose();
            } while (watch.ElapsedMilliseconds < 10000);
            // The mutex goes a moment before the process does.
            Thread.Sleep(750);
        }
    }
}
