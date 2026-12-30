using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HacKey.E2E
{
    /// <summary>
    /// The last key events on the machine and who sent each ("hk" is HacKey's marked input), to explain a
    /// failure. Installed after HacKey, so it also sees what HacKey swallows.
    /// </summary>
    internal static class KeyTap
    {
        [StructLayout(LayoutKind.Sequential)] private struct Event { public int vk, scan, flags, time; public IntPtr extra; }
        private delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, Hook proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string name);

        private static readonly Queue<string> Last = new Queue<string>();
        private static Control _thread;
        private static IntPtr _hook;
        private static Hook _proc;

        public static void Start()
        {
            var ready = new ManualResetEvent(false);
            new Thread(() =>
            {
                _thread = new Control();
                var handle = _thread.Handle;
                ready.Set();
                Application.Run();
            }) { IsBackground = true }.Start();
            ready.WaitOne();
        }

        /// <summary>Call once HacKey is running: the newest hook is asked first.</summary>
        public static void Reinstall()
        {
            _thread.Invoke((Action)(() =>
            {
                if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
                _proc = (code, w, l) =>
                {
                    if (code >= 0)
                    {
                        var e = (Event)Marshal.PtrToStructure(l, typeof(Event));
                        lock (Last)
                        {
                            Last.Enqueue(e.vk + ((e.flags & 0x80) != 0 ? "up" : "dn") + (e.extra != IntPtr.Zero ? "-hk" : ""));
                            while (Last.Count > 30) Last.Dequeue();
                        }
                    }
                    return CallNextHookEx(IntPtr.Zero, code, w, l);
                };
                _hook = SetWindowsHookEx(13, _proc, GetModuleHandle(null), 0);
            }));
        }

        public static string Recent { get { lock (Last) return string.Join(" ", Last.ToArray()); } }
    }
}
