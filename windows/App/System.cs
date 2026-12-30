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

        public static bool OpensAtLogin
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    if (key != null && key.GetValue("HacKey") != null) return true;
                return Schtasks("/query /tn " + Task) == 0;
            }
        }

        /// <summary>Returns why it failed, or null. An administrator start needs a scheduled task: Run cannot elevate.</summary>
        public static string SetOpensAtLogin(bool on, bool asAdmin)
        {
            var path = "\"" + Application.ExecutablePath + "\"";
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    key.DeleteValue("HacKey", false);
                    if (Schtasks("/query /tn " + Task) == 0 && Schtasks("/delete /f /tn " + Task) != 0)
                        return "The administrator startup task can only be removed while HacKey runs as administrator.";
                    if (!on) return null;
                    if (asAdmin && Elevated)
                    {
                        if (Schtasks("/create /f /sc onlogon /rl highest /tn " + Task + " /tr \"\\\"" + Application.ExecutablePath + "\\\"\"") != 0)
                            return "Windows would not create the startup task.";
                    }
                    else key.SetValue("HacKey", path);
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
