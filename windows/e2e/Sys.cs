using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HacKey.E2E
{
    /// <summary>Real keyboard and mouse input, as a person's would arrive.</summary>
    internal static class Sys
    {
        [StructLayout(LayoutKind.Sequential)] private struct MOUSE { public int dx, dy, data; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] private struct KEY { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] private struct UNION { [FieldOffset(0)] public MOUSE mouse; [FieldOffset(0)] public KEY key; }
        [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public UNION u; }

        [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenThread(int access, bool inherit, int id);
        [DllImport("kernel32.dll")] public static extern int SuspendThread(IntPtr thread);
        [DllImport("kernel32.dll")] public static extern int ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] private struct GUITHREADINFO { public int size, flags; public IntPtr a, b, c, d, e, f; public int l, t, r, bottom; }
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(int thread, ref GUITHREADINFO info);

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int sx, int sy, int operation);
        [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr window, out int process);

        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);

        public static string ForegroundTitle { get { var s = new StringBuilder(512); GetWindowText(GetForegroundWindow(), s, 512); return s.ToString(); } }
        public static string ForegroundClass { get { var s = new StringBuilder(256); GetClassName(GetForegroundWindow(), s, 256); return s.ToString(); } }

        /// <summary>The app in front has its menu bar or a menu active.</summary>
        public static bool InMenuMode
        {
            get
            {
                var info = new GUITHREADINFO { size = Marshal.SizeOf(typeof(GUITHREADINFO)) };
                return GetGUIThreadInfo(0, ref info) && (info.flags & 0x4) != 0;
            }
        }

        private static void Send(INPUT input)
        {
            if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(INPUT))) != 1) throw new Exception("SendInput failed " + Marshal.GetLastWin32Error());
            Thread.Sleep(15);
        }

        public static void Down(int vk) { Key(vk, true); }
        public static void Up(int vk) { Key(vk, false); }

        private static void Key(int vk, bool down)
        {
            uint flags = (down ? 0u : 2u) | (HacKey.Core.Vk.IsExtended(vk) ? 1u : 0u);
            Send(new INPUT { type = 1, u = new UNION { key = new KEY { vk = (ushort)vk, scan = (ushort)MapVirtualKey((uint)vk, 0), flags = flags } } });
        }

        /// <summary>Holds the first keys, taps the last, releases in reverse.</summary>
        public static void Press(params int[] keys)
        {
            foreach (var k in keys) Down(k);
            for (int i = keys.Length - 1; i >= 0; i--) Up(keys[i]);
            Thread.Sleep(60);
        }

        public static void Type(string text)
        {
            foreach (var c in text)
                Press(c == ' ' ? 0x20 : (int)char.ToUpperInvariant(c));
        }

        /// <summary>
        /// Puts the pointer somewhere the way a mouse does. SetCursorPos alone sends no movement, and Windows
        /// may then lose the first wheel turn over the new spot.
        /// </summary>
        public static void Hover(int x, int y)
        {
            SetCursorPos(x, y);
            Send(new INPUT { type = 0, u = new UNION { mouse = new MOUSE { dx = 1, flags = 1 } } });
            Send(new INPUT { type = 0, u = new UNION { mouse = new MOUSE { dx = -1, flags = 1 } } });
            Thread.Sleep(100);
        }

        public static void Click(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(50);
            Send(new INPUT { type = 0, u = new UNION { mouse = new MOUSE { flags = 2 } } });
            Send(new INPUT { type = 0, u = new UNION { mouse = new MOUSE { flags = 4 } } });
            Thread.Sleep(100);
        }

        [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadKeyboardLayout(string klid, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(int thread);
        [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint flags);

        /// <summary>The physical key with this scan code, as a keyboard with that layout would report it.</summary>
        public static void TapScan(int scan, IntPtr layout)
        {
            var vk = (ushort)MapVirtualKeyEx((uint)scan, 1, layout);
            Send(new INPUT { type = 1, u = new UNION { key = new KEY { vk = vk, scan = (ushort)scan } } });
            Send(new INPUT { type = 1, u = new UNION { key = new KEY { vk = vk, scan = (ushort)scan, flags = 2 } } });
        }

        /// <summary>A key event with no pause after it, for hammering.</summary>
        public static void Quick(int vk, bool down)
        {
            var input = new INPUT { type = 1, u = new UNION { key = new KEY { vk = (ushort)vk, scan = (ushort)MapVirtualKey((uint)vk, 0), flags = down ? 0u : 2u } } };
            SendInput(1, new[] { input }, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void RightClick(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(50);
            Send(new INPUT { type = 0, u = new UNION { mouse = new MOUSE { flags = 8 } } });
            Send(new INPUT { type = 0, u = new UNION { mouse = new MOUSE { flags = 16 } } });
            Thread.Sleep(100);
        }

        public static void ReleaseModifiers()
        {
            foreach (var vk in new[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
                if ((GetAsyncKeyState(vk) & 0x8000) != 0) Up(vk);
        }

        public static void Screenshot(string path)
        {
            // Every display, including ones left of or above the main one.
            var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
            using (var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    var target = g.GetHdc();
                    var screen = GetDC(IntPtr.Zero);
                    // SRCCOPY | CAPTUREBLT: without the second the layered label window is not in the picture.
                    BitBlt(target, 0, 0, bounds.Width, bounds.Height, screen, bounds.X, bounds.Y, 0x00CC0020 | 0x40000000);
                    ReleaseDC(IntPtr.Zero, screen);
                    g.ReleaseHdc(target);
                }
                bitmap.Save(path, ImageFormat.Png);
            }
        }
    }
}
