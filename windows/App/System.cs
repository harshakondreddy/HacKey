using System;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HacKey
{
    /// <summary>Nothing is logged unless --log was given.</summary>
    internal static class Log
    {
        public static string Path;
        private static readonly object Gate = new object();

        public static void Line(string text)
        {
            if (Path == null) return;
            try
            {
                lock (Gate) File.AppendAllText(Path, DateTime.Now.ToString("HH:mm:ss.fff ") + text + Environment.NewLine);
            }
            catch (IOException) { }
        }
    }

    /// <summary>
    /// Compiles HacKey's own code ahead of time, off the hook's thread. Left to the first keystroke, that can
    /// take long enough on a busy machine for Windows to drop the keyboard hook.
    /// </summary>
    internal static class Warmup
    {
        public static void Compile()
        {
            var thread = new Thread(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
                foreach (var type in typeof(Warmup).Assembly.GetTypes())
                {
                    if (type.ContainsGenericParameters) continue;
                    foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
                    {
                        if (method.IsAbstract || method.ContainsGenericParameters) continue;
                        try { RuntimeHelpers.PrepareMethod(method.MethodHandle); }
                        catch (Exception) { } // imported methods have no code to compile
                    }
                }
                Log.Line("compiled ahead in " + watch.ElapsedMilliseconds + "ms");
            }) { IsBackground = true, Name = "warm-up", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }
    }

    internal static class Windows10
    {
        public static bool DarkTheme
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key != null && key.GetValue("AppsUseLightTheme") is int value && value == 0;
            }
        }

        public static bool Elevated
        {
            get
            {
                using (var identity = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>
        /// An administrator account running without the rights: Windows can raise it. A standard account would be
        /// asked for another account's password, and HacKey would then run as that person, with their settings.
        /// </summary>
        public static bool CanElevate
        {
            get
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    int kind, needed;
                    // TokenElevationType; 3 is "limited".
                    return Native.GetTokenInformation(identity.Token, 18, out kind, sizeof(int), out needed) && kind == 3;
                }
            }
        }

        // Task Manager's "Disabled" is noted here; the Run entry itself stays.
        private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        private static bool DisabledInTaskManager
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                    return key != null && key.GetValue("HacKey") is byte[] state && state.Length > 0 && (state[0] & 1) != 0;
            }
        }

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Task = "HacKey";

        private static int Schtasks(string arguments)
        {
            using (var process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments) { CreateNoWindow = true, UseShellExecute = false }))
            {
                process.WaitForExit();
                return process.ExitCode;
            }
        }

        // Asking about the task starts a program, far too slow to do on the keyboard hook's thread every time.
        private static volatile object _opensAtLogin;

        /// <summary>Task Manager can change it behind HacKey's back: look again when the panel opens.</summary>
        public static void LookAtLoginAgain() { _opensAtLogin = null; }

        public static bool OpensAtLogin
        {
            get
            {
                var known = _opensAtLogin;
                if (known != null) return (bool)known;
                bool opens;
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    opens = key != null && key.GetValue("HacKey") != null && !DisabledInTaskManager;
                opens = opens || HasElevatedTask;
                _opensAtLogin = opens;
                return opens;
            }
        }

        /// <summary>Marks the start made at sign-in, which never asks for administrator rights.</summary>
        public const string AtLogin = "--login";

        public static string LoginCommand(string exe) { return "\"" + exe + "\" " + AtLogin; }

        /// <summary>
        /// Earlier builds could start HacKey elevated at sign-in through a scheduled task. That is gone: the
        /// program sits where any of the user's own programs could replace it. This finds a task left behind.
        /// </summary>
        public static bool HasElevatedTask { get { return Schtasks("/query /tn " + Task) == 0; } }

        /// <summary>Returns why it failed, or null. Always an ordinary start, without administrator rights.</summary>
        public static string SetOpensAtLogin(bool on)
        {
            _opensAtLogin = null;
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    key.DeleteValue("HacKey", false);
                    if (HasElevatedTask && Schtasks("/delete /f /tn " + Task) != 0)
                        return "The administrator startup task can only be removed while HacKey runs as administrator.";
                    if (!on) return null;
                    using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                        if (approved != null) approved.DeleteValue("HacKey", false);
                    key.SetValue("HacKey", LoginCommand(Application.ExecutablePath));
                }
                return null;
            }
            catch (Exception error) when (error is UnauthorizedAccessException || error is System.Security.SecurityException || error is System.ComponentModel.Win32Exception)
            {
                return error.Message;
            }
        }
    }
}
