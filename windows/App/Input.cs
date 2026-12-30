using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using HacKey.Core;

namespace HacKey
{
    /// <summary>Real clicks, keys and wheel turns, stamped so HacKey's own hooks ignore them.</summary>
    internal static class Input
    {
        public static readonly IntPtr Marker = new IntPtr(0x4B455948);

        private const uint KeyUp = 0x2, Extended = 0x1;
        private const uint LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10, Wheel = 0x800, HWheel = 0x1000, Move = 0x1, Absolute = 0x8000, VirtualDesk = 0x4000;

        private static Native.INPUT Key(int vk, bool down)
        {
            var flags = (down ? 0u : KeyUp) | (Vk.IsExtended(vk) ? Extended : 0u);
            var scan = (ushort)Native.MapVirtualKeyEx((uint)vk, 0, IntPtr.Zero);
            return new Native.INPUT { type = 1, u = new Native.INPUTUNION { key = new Native.KEYBDINPUT { vk = (ushort)vk, scan = scan, flags = flags, extraInfo = Marker } } };
        }

        private static Native.INPUT Mouse(uint flags, int data = 0)
        {
            return new Native.INPUT { type = 0, u = new Native.INPUTUNION { mouse = new Native.MOUSEINPUT { flags = flags, mouseData = data, extraInfo = Marker } } };
        }

        private static void Send(IEnumerable<Native.INPUT> inputs)
        {
            var array = inputs.ToArray();
            if (array.Length == 0) return;
            if (Native.SendInput((uint)array.Length, array, Marshal.SizeOf(typeof(Native.INPUT))) != array.Length)
                Log.Line("SendInput was blocked, error " + Marshal.GetLastWin32Error());
        }

        private static readonly BlockingCollection<Action> Waiting = new BlockingCollection<Action>();

        static Input()
        {
            new Thread(() =>
            {
                foreach (var action in Waiting.GetConsumingEnumerable())
                {
                    try { action(); }
                    catch (Exception error) { Log.Line("input: " + error); }
                }
            }) { IsBackground = true, Name = "input", Priority = ThreadPriority.Highest }.Start();
        }

        /// <summary>
        /// Injects after the keyboard hook has returned, in order. SendInput from inside the hook cannot call that
        /// same hook, so Windows waits for it to time out and then lets the original key through.
        /// </summary>
        public static void Queue(Action action) { Waiting.Add(action); }

        /// <summary>An unused key: releasing Alt or Win afterwards then opens no menu.</summary>
        public static void Mask() { Send(new[] { Key(Vk.Mask, true), Key(Vk.Mask, false) }); }

        public static void Modifier(int vk, bool down)
        {
            if (down) Send(new[] { Key(vk, true) });
            else Send(new[] { Key(Vk.Mask, true), Key(Vk.Mask, false), Key(vk, false) });
        }

        private static readonly Dictionary<Mods, int> KeyFor = new Dictionary<Mods, int>
        {
            { Mods.Ctrl, Vk.LControl }, { Mods.Shift, Vk.LShift }, { Mods.Alt, Vk.LAlt }, { Mods.Win, Vk.LWin },
        };

        /// <summary>
        /// Held keys that are up for Windows only because they were lifted here. The router must not take them
        /// for released: a scroll key held down repeats while they are.
        /// </summary>
        private static volatile int[] _lifted = new int[0];

        public static bool IsLifted(int vk) { return Array.IndexOf(_lifted, vk) >= 0; }

        // Changed from the hook, input and scan threads.
        private static readonly object Lifting = new object();

        /// <summary>Lifts the held modifiers that are not wanted and presses the wanted ones that are missing.</summary>
        private static List<Native.INPUT> Lift(Mods wanted, IList<int> held, out List<int> lifted, out List<int> added)
        {
            lifted = held.Where(vk => (wanted & Vk.ModifierOf(vk)) == 0).ToList();
            added = KeyFor.Where(p => (wanted & p.Key) != 0 && !held.Any(vk => Vk.ModifierOf(vk) == p.Key)).Select(p => p.Value).ToList();
            _lifted = lifted.ToArray();
            var inputs = new List<Native.INPUT>();
            if (lifted.Count > 0) { inputs.Add(Key(Vk.Mask, true)); inputs.Add(Key(Vk.Mask, false)); }
            inputs.AddRange(lifted.Select(vk => Key(vk, false)));
            inputs.AddRange(added.Select(vk => Key(vk, true)));
            return inputs;
        }

        private static List<Native.INPUT> Restore(IEnumerable<int> lifted, IList<int> added, Func<int, bool> stillHeld)
        {
            var inputs = new List<Native.INPUT>();
            if (added.Count > 0) { inputs.Add(Key(Vk.Mask, true)); inputs.Add(Key(Vk.Mask, false)); }
            inputs.AddRange(added.Select(vk => Key(vk, false)));
            var back = lifted.Where(stillHeld).ToList();
            inputs.AddRange(back.Select(vk => Key(vk, true)));
            // The user's own release must not then read as a lone Alt or Win press.
            if (back.Count > 0) { inputs.Add(Key(Vk.Mask, true)); inputs.Add(Key(Vk.Mask, false)); }
            return inputs;
        }

        /// <returns>The held modifiers that were pressed again afterwards.</returns>
        public static List<int> PressKey(KeyCombo combo, IList<int> held)
        {
            List<int> lifted, added;
            // Left up by a scroll and still held: Windows has to see them again before this key.
            var back = _lifted.Where(held.Contains).Select(vk => Key(vk, true)).ToList();
            var inputs = Lift(combo.Modifiers, held, out lifted, out added);
            inputs.InsertRange(0, back);
            inputs.Add(Key(combo.Code, true));
            inputs.Add(Key(combo.Code, false));
            inputs.AddRange(Restore(lifted, added, _ => true));
            Send(inputs);
            _lifted = new int[0];
            return lifted;
        }

        /// <summary>
        /// Positive dy scrolls up, positive dx scrolls left. A held Ctrl must not turn it into a zoom, so held
        /// modifiers are lifted, and left up: pressing them again straight away raced with the person letting
        /// go, which lit the app's menu bar. They are pressed again only if another key follows while still held.
        /// </summary>
        public static void Scroll(int dx, int dy, Func<IList<int>> held)
        {
            var lifted = held().Where(vk => !IsLifted(vk)).ToList();
            var inputs = new List<Native.INPUT>();
            if (lifted.Count > 0)
            {
                inputs.Add(Key(Vk.Mask, true));
                inputs.Add(Key(Vk.Mask, false));
                inputs.AddRange(lifted.Select(vk => Key(vk, false)));
                lock (Lifting) _lifted = _lifted.Concat(lifted).ToArray();
            }
            if (dy != 0) inputs.Add(Mouse(Wheel, dy));
            if (dx != 0) inputs.Add(Mouse(HWheel, -dx));
            if (Log.Path != null)
            {
                Native.POINT at;
                Native.GetCursorPos(out at);
                Log.Line("scroll " + dx + "," + dy + " at " + at.X + "," + at.Y + " over " + Native.ClassOf(Native.WindowFromPoint(at)) + ", lift [" + string.Join(",", lifted) + "]");
            }
            Send(inputs);
        }

        public static bool AnyLifted { get { return _lifted.Length > 0; } }

        /// <summary>The person has pressed or let go of this key themselves: Windows knows its state again.</summary>
        public static void Heard(int vk) { lock (Lifting) _lifted = _lifted.Where(k => k != vk).ToArray(); }

        public static void Forget() { lock (Lifting) _lifted = new int[0]; }

        /// <summary>
        /// Presses again what is lifted and still held, then the person's key that needs them, as it arrived:
        /// its scan code and extended bit tell a numpad key from its twin.
        /// </summary>
        public static void PressAgain(int key, int scan, bool extended, IList<int> held)
        {
            var inputs = _lifted.Where(held.Contains).Select(vk => Key(vk, true)).ToList();
            inputs.Add(Theirs(key, scan, extended, true));
            Send(inputs);
            // Only now: the hook must not take them for released while this is on its way.
            Forget();
        }

        public static void Release(int key, int scan, bool extended) { Send(new[] { Theirs(key, scan, extended, false) }); }

        private static Native.INPUT Theirs(int key, int scan, bool extended, bool down)
        {
            var input = Key(key, down);
            input.u.key.scan = (ushort)scan;
            input.u.key.flags = (down ? 0u : KeyUp) | (extended ? Extended : 0u);
            return input;
        }

        public static void MoveMouse(int x, int y)
        {
            Native.SetCursorPos(x, y);
            // A move event as well, so hover effects and web pages see the pointer arrive.
            var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            var input = Mouse(Move | Absolute | VirtualDesk);
            input.u.mouse.dx = (int)Math.Round((x - screen.Left) * 65535.0 / Math.Max(1, screen.Width - 1));
            input.u.mouse.dy = (int)Math.Round((y - screen.Top) * 65535.0 / Math.Max(1, screen.Height - 1));
            Send(new[] { input });
        }

        /// <summary>Runs off the UI thread. held() is what the user is physically holding right now.</summary>
        public static List<int> Click(int x, int y, ClickKind kind, Func<IList<int>> held)
        {
            List<int> lifted, added;
            var command = kind == ClickKind.Command;
            // Ctrl+Enter: let the user's Ctrl come up first, so its release cannot land in the middle of the click.
            for (int waited = 0; command && waited < 500 && held().Any(vk => Vk.ModifierOf(vk) == Mods.Ctrl); waited += 10) Thread.Sleep(10);
            // A Ctrl-click then presses Ctrl itself, whatever is still held.
            var holding = held().Where(vk => !command || Vk.ModifierOf(vk) != Mods.Ctrl).ToList();
            var prefix = Lift(command ? Mods.Ctrl : Mods.None, holding, out lifted, out added);
            Log.Line("input " + kind + ": lift [" + string.Join(",", lifted) + "] add [" + string.Join(",", added) + "]");
            MoveMouse(x, y);
            // Web apps ignore a right-click that arrives in the same instant as the pointer.
            Thread.Sleep(kind == ClickKind.Right ? 60 : 15);
            // One SendInput call: nothing the user does can land between the modifiers and the button.
            prefix.Add(Mouse(kind == ClickKind.Right ? RightDown : LeftDown));
            if (kind == ClickKind.Right)
            {
                Send(prefix);
                Thread.Sleep(40);
                Send(new[] { Mouse(RightUp) });
            }
            else
            {
                prefix.Add(Mouse(LeftUp));
                Send(prefix);
                if (kind == ClickKind.Double)
                {
                    Thread.Sleep(40);
                    Send(new[] { Mouse(LeftDown), Mouse(LeftUp) });
                }
            }
            Thread.Sleep(15);
            var now = held();
            var restored = lifted.Where(now.Contains).ToList();
            Send(Restore(lifted, added.Where(vk => !now.Contains(vk)).ToList(), now.Contains));
            _lifted = new int[0];
            return restored;
        }
    }
}
