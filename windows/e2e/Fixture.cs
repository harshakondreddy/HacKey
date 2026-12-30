using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HacKey.E2E
{
    /// <summary>A plain window that stays on top without taking the keyboard.</summary>
    internal sealed class CoverForm : Form
    {
        public CoverForm(Rectangle bounds)
        {
            Text = "HacKey Cover";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            BackColor = Color.DimGray;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }
    }

    /// <summary>The window HacKey is pointed at. It records everything that actually reaches it.</summary>
    internal sealed class Fixture : Form
    {
        private readonly List<string> _events = new List<string>();
        public TextBox Notes, Long;

        /// <summary>The wheel turns this window was given, with the keys Windows said were down (8 is Ctrl).</summary>
        public readonly System.Collections.Generic.List<string> Wheel = new System.Collections.Generic.List<string>();

        /// <summary>The last key messages this window was given, to explain a menu that lit up.</summary>
        public readonly System.Collections.Generic.Queue<string> Messages = new System.Collections.Generic.Queue<string>();

        private sealed class WheelWatch : IMessageFilter
        {
            public System.Collections.Generic.List<string> Into;
            public System.Collections.Generic.Queue<string> Typed;
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg == 0x20A) lock (Into) Into.Add("flags " + (m.WParam.ToInt64() & 0xFFFF) + " delta " + (short)(m.WParam.ToInt64() >> 16));
                if (m.Msg >= 0x100 && m.Msg <= 0x105)
                    lock (Typed)
                    {
                        Typed.Enqueue((m.Msg >= 0x104 ? "sys" : "") + ((m.Msg & 1) == 0 ? "down " : "up ") + m.WParam);
                        while (Typed.Count > 24) Typed.Dequeue();
                    }
                return false;
            }
        }
        public Button Alpha, Bravo, Menued, Hidden;

        public void Record(string what) { lock (_events) _events.Add(what); }
        public string[] Recorded { get { lock (_events) return _events.ToArray(); } }
        public void ClearRecorded() { lock (_events) _events.Clear(); lock (Wheel) Wheel.Clear(); }

        private Button Add(string name, int x, int y)
        {
            var button = new Button { Text = name, Bounds = new Rectangle(x, y, 150, 34) };
            button.MouseUp += (s, e) =>
            {
                var kind = e.Button == MouseButtons.Right ? "right" : (ModifierKeys & Keys.Control) != 0 ? "ctrl" : "click";
                Record(kind + ":" + name);
            };
            Controls.Add(button);
            return button;
        }

        public Fixture()
        {
            Text = "HacKey Fixture";
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(40, 30, 760, 560);
            Alpha = Add("Alpha Button", 20, 20);
            Bravo = Add("Bravo Button", 190, 20);
            Menued = Add("Delta Menu", 360, 20);
            Hidden = Add("Hidden Button", 540, 20);
            var check = new CheckBox { Text = "Charlie Check", Bounds = new Rectangle(20, 70, 160, 28) };
            check.CheckedChanged += (s, e) => Record("check:" + check.Checked);
            Notes = new TextBox { AccessibleName = "Notes field", Bounds = new Rectangle(20, 110, 400, 28) };
            Long = new TextBox { AccessibleName = "Long text", Multiline = true, ScrollBars = ScrollBars.Vertical, Bounds = new Rectangle(20, 160, 400, 300), WordWrap = false };
            Long.Text = string.Join("\r\n", Enumerable.Range(1, 400).Select(i => "line number " + i));
            Controls.Add(check);
            Controls.Add(Notes);
            Controls.Add(Long);
            // Classic Win32 menus, as most desktop programs use.
            var file = new MenuItem("&File");
            file.MenuItems.Add(new MenuItem("Open Thing", (s, e) => Record("menu:open")));
            file.MenuItems.Add(new MenuItem("Save Thing", (s, e) => Record("menu:save")));
            Menu = new MainMenu(new[] { file });
            Menued.ContextMenu = new ContextMenu(new[]
            {
                new MenuItem("Paste Special", (s, e) => Record("context:paste")),
                new MenuItem("Rename Item", (s, e) => Record("context:rename")),
            });
        }

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        public T On<T>(Func<T> read) { return (T)Invoke(read); }
        public void Do(Action action) { Invoke(action); }
        public int TopLine { get { return On(() => (int)SendMessage(Long.Handle, 0xCE, IntPtr.Zero, IntPtr.Zero)); } }

        public static Fixture Start()
        {
            Fixture fixture = null;
            var ready = new ManualResetEvent(false);
            var thread = new Thread(() =>
            {
                fixture = new Fixture();
                fixture.Shown += (s, e) => ready.Set();
                Application.AddMessageFilter(new WheelWatch { Into = fixture.Wheel, Typed = fixture.Messages });
                Application.Run(fixture);
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!ready.WaitOne(90000)) throw new Exception("the fixture window did not appear");
            return fixture;
        }
    }
}
