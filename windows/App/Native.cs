using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using HacKey.Core;

namespace HacKey
{
    internal static class Native
    {
        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        public delegate bool EnumProc(IntPtr window, IntPtr lParam);
        public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr window, int idObject, int idChild, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public int vkCode, scanCode, flags, time; public IntPtr extraInfo; }
        [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT pt; public int mouseData, flags, time; public IntPtr extraInfo; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int Width, Height; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public Rect ToRect() { return new Rect(Left, Top, Right - Left, Bottom - Top); }
        }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy, mouseData; public uint flags, time; public IntPtr extraInfo; }
        [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extraInfo; }
        [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mouse;
            [FieldOffset(0)] public KEYBDINPUT key;
        }
        [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }

        [StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public int cbSize, dwTime; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool ChangeWindowMessageFilter(uint message, uint flag);
        [DllImport("advapi32.dll")] public static extern bool GetTokenInformation(IntPtr token, int kind, out int information, int length, out int needed);
        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int process);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr layout);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr window, StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out RECT rect);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT point, uint flags);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out RECT value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destinationDc, ref POINT destination, ref SIZE size, IntPtr sourceDc, ref POINT source, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr handle);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr handle);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);

        public static string ClassOf(IntPtr window)
        {
            var name = new StringBuilder(256);
            GetClassName(window, name, name.Capacity);
            return name.ToString();
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool DeleteFile(string path);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr window, string app, string classes);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int id);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, System.Text.StringBuilder name, ref int size);

        /// <summary>Program name without ".exe", lower case. Cheap enough to ask from inside the keyboard hook.</summary>
        public static string ProgramOf(IntPtr window)
        {
            var name = NameOfProcess(ProcessOf(window));
            if (name != "applicationframehost") return name;
            // A Store app's window belongs to a shared frame: the app is the child that is someone else.
            var frame = ProcessOf(window);
            var hosted = 0;
            EnumChildWindows(window, (child, _) =>
            {
                if (ProcessOf(child) == frame) return true;
                hosted = ProcessOf(child);
                return false;
            }, IntPtr.Zero);
            return hosted == 0 ? name : NameOfProcess(hosted);
        }

        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr data);

        /// <summary>The visible windows directly inside this one.</summary>
        public static List<IntPtr> Children(IntPtr window)
        {
            var list = new List<IntPtr>();
            EnumChildWindows(window, (child, _) =>
            {
                if (GetParent(child) == window && IsWindowVisible(child)) list.Add(child);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);

        private static string NameOfProcess(int id)
        {
            var process = OpenProcess(0x1000, false, id);
            if (process == IntPtr.Zero) return "";
            var name = new System.Text.StringBuilder(1024);
            int size = name.Capacity;
            var found = QueryFullProcessImageName(process, 0, name, ref size);
            CloseHandle(process);
            return found ? System.IO.Path.GetFileNameWithoutExtension(name.ToString()).ToLowerInvariant() : "";
        }

        public static string TitleOf(IntPtr window)
        {
            var text = new System.Text.StringBuilder(256);
            GetWindowText(window, text, 256);
            return text.ToString();
        }

        public static int ProcessOf(IntPtr window)
        {
            int id;
            GetWindowThreadProcessId(window, out id);
            return id;
        }

        public static bool Cloaked(IntPtr window)
        {
            int value;
            return DwmGetWindowAttribute(window, 14, out value, 4) == 0 && value != 0;
        }

        /// <summary>The window as drawn, without the invisible resize border.</summary>
        public static Rect Bounds(IntPtr window)
        {
            RECT rect;
            if (DwmGetWindowAttribute(window, 9, out rect, Marshal.SizeOf(typeof(RECT))) != 0) GetWindowRect(window, out rect);
            return rect.ToRect();
        }

        /// <summary>Visible top-level windows, front to back.</summary>
        public static List<IntPtr> Windows()
        {
            var list = new List<IntPtr>();
            EnumWindows((window, _) =>
            {
                if (IsWindowVisible(window) && !IsIconic(window) && !Cloaked(window)) list.Add(window);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static double ScaleAt(int x, int y)
        {
            try
            {
                uint dpiX, dpiY;
                if (GetDpiForMonitor(MonitorFromPoint(new POINT { X = x, Y = y }, 2), 0, out dpiX, out dpiY) == 0) return dpiX / 96.0;
            }
            catch (DllNotFoundException) { }
            return 1;
        }
    }
}
