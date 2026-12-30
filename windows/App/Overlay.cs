using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using HacKey.Core;
using Rect = HacKey.Core.Rect;

namespace HacKey
{
    internal sealed class Badge
    {
        public string Label, Role;
        public Rect Frame;
        public bool Focused;
    }

    /// <summary>Draws the badges. Pure drawing, so previews and the screen share it.</summary>
    internal static class Painter
    {
        public static List<Rect> Layout(Graphics g, Font font, IList<Badge> badges, Rect screen, double scale)
        {
            var placed = new List<Rect>();
            float size = font.Size;
            // A badge that has to move must not end up over a menu name.
            var menus = badges.Where(b => b.Role == "MenuBarItem")
                .Select(b => new Rect(b.Frame.X - screen.X, b.Frame.Y - screen.Y, b.Frame.Width, b.Frame.Height)).ToList();
            foreach (var badge in badges)
            {
                var text = g.MeasureString(badge.Label.ToUpperInvariant(), font, PointF.Empty, StringFormat.GenericTypographic);
                double width = Math.Ceiling(text.Width + size * 0.64), height = Math.Ceiling(size * 1.25);
                var local = new Rect(badge.Frame.X - screen.X, badge.Frame.Y - screen.Y, badge.Frame.Width, badge.Frame.Height);
                Core.Point anchor;
                // Menu-bar names take their badge underneath, taskbar buttons at their top edge: the name stays readable.
                if (badge.Role == "MenuBarItem") anchor = new Core.Point(local.MidX, local.MaxY + height / 2 - 2 * scale);
                else if (badge.Role == "TaskbarItem") anchor = new Core.Point(local.MidX, local.Y + height / 3);
                // A drop-down's value starts at its left edge: sit before it, however tall the box is.
                else if ((badge.Role == "ComboBox" || badge.Role == "PopUp") && local.Width >= 80 * scale) anchor = new Core.Point(local.X + 5 * scale - width / 2, local.MidY);
                // An icon with its name underneath: the top corner is empty, the bottom is the name.
                else if ((badge.Role == "ListItem" || badge.Role == Item.Openable) && local.Height >= 50 * scale && local.Width < 160 * scale)
                    anchor = new Core.Point(local.X + width / 2, local.Y + height / 2);
                // A name in a tree starts at its left edge: sit before it, over the icon.
                else if (badge.Role == "TreeRow" && local.Height <= 30 * scale && local.Width < 250 * scale && local.X >= width)
                    anchor = new Core.Point(local.X + 2 * scale - width / 2, local.MidY);
                // A link, check box or tight little button has no padding to sit on: end the badge where it begins.
                else if (local.Width >= 80 * scale && local.Height <= BareHeight(badge.Role) * scale)
                {
                    // At the screen's edge there is no room in front, and pushed back it would cover the first letters.
                    anchor = local.X >= width * 0.8 ? new Core.Point(local.X - width / 2, local.MidY)
                        : new Core.Point(local.X + width / 2, local.MaxY + height / 2 - 2 * scale);
                }
                else anchor = Geometry.BadgeAnchor(local, width, height, scale);
                var rect = Geometry.BadgeRect(anchor, width, height, screen.Width, screen.Height);
                // The window's icon sits right above the first menu: keep its badge on the icon instead.
                if (badge.Role == "MenuBarItem" && menus.Any(m => !m.Equals(local) && rect.Intersects(m)))
                    rect = Geometry.BadgeRect(local.Center, width, height, screen.Width, screen.Height);
                placed.Add(Geometry.StepAside(rect, placed, screen.Width, screen.Height, menus));
            }
            return placed;
        }

        private static int BareHeight(string role)
        {
            return role == "Hyperlink" || role == "CheckBox" || role == "RadioButton" ? 36 : role == "Button" ? 24 : 0;
        }

        private static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static readonly Color Green = Color.FromArgb(52, 199, 89);

        public static void Ring(Graphics g, RectangleF r, double scale)
        {
            bool contrast = SystemInformation.HighContrast;
            var colour = contrast ? SystemColors.Highlight : Green;
            using (var path = Round(r, (float)(8 * scale)))
            using (var fill = new SolidBrush(Color.FromArgb(contrast ? 0 : 36, colour)))
            using (var pen = new Pen(Color.FromArgb(contrast ? 255 : 242, colour), (float)((contrast ? 4 : 2) * scale)))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
        }

        public static void Draw(Graphics g, Font font, Badge badge, RectangleF r, bool darkTheme, double scale)
        {
            if (SystemInformation.HighContrast)
            {
                // The user's own high-contrast colours, flat: no sheen or shadow to wash them out.
                using (var path = Round(r, (float)(4 * scale)))
                using (var fill = new SolidBrush(badge.Focused ? SystemColors.Highlight : SystemColors.Window))
                using (var edge = new Pen(SystemColors.WindowText, (float)(2 * scale)))
                using (var brush = new SolidBrush(badge.Focused ? SystemColors.HighlightText : SystemColors.WindowText))
                using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(fill, path);
                    g.DrawPath(edge, path);
                    g.DrawString(badge.Label.ToUpperInvariant(), font, brush, r, format);
                }
                return;
            }
            // Light look: dark badges with white letters. Dark look: light badges with black letters.
            var face = badge.Focused ? Green : darkTheme ? Color.FromArgb(247, 224, 224, 224) : Color.FromArgb(247, 36, 36, 36);
            var ink = badge.Focused || darkTheme ? Color.Black : Color.White;
            float radius = r.Height * 0.32f;
            for (int i = 3; i >= 1; i--)
            {
                var halo = r;
                halo.Inflate(i * (float)scale * 0.8f, i * (float)scale * 0.8f);
                halo.Offset(0, (float)scale);
                using (var path = Round(halo, radius + i))
                using (var shade = new SolidBrush(Color.FromArgb(22, Color.Black))) g.FillPath(shade, path);
            }
            using (var path = Round(r, radius))
            {
                using (var fill = new SolidBrush(face)) g.FillPath(fill, path);
                using (var sheen = new LinearGradientBrush(RectangleF.Inflate(r, 0, 1), Color.FromArgb(darkTheme ? 115 : 46, Color.White), Color.FromArgb(0, Color.White), 90f))
                    g.FillPath(sheen, path);
                using (var edge = new Pen(Color.FromArgb(128, darkTheme ? Color.Black : Color.White), (float)scale)) g.DrawPath(edge, path);
            }
            using (var brush = new SolidBrush(ink))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(badge.Label.ToUpperInvariant(), font, brush, r, format);
        }

        /// <summary>Only what you have typed, in a pill at the bottom centre.</summary>
        public static RectangleF PillRect(Graphics g, Font font, string text, SizeF screen, double scale)
        {
            var size = g.MeasureString(text, font);
            float width = size.Width + (float)(36 * scale), height = (float)(38 * scale);
            return new RectangleF((screen.Width - width) / 2, screen.Height - (float)(104 * scale), width, height);
        }

        public static void Pill(Graphics g, Font font, string text, RectangleF r, bool darkTheme, double scale)
        {
            using (var path = Round(r, r.Height / 2))
            using (var fill = new SolidBrush(darkTheme ? Color.FromArgb(225, 30, 30, 30) : Color.FromArgb(235, 248, 248, 248)))
            using (var edge = new Pen(Color.FromArgb(70, darkTheme ? Color.White : Color.Black), (float)scale))
            using (var brush = new SolidBrush(darkTheme ? Color.White : Color.Black))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
                g.DrawString(text, font, brush, r, format);
            }
        }

        public static Font BadgeFont(float size, double scale) { return new Font("Consolas", (float)(size * scale), FontStyle.Bold, GraphicsUnit.Pixel); }
        public static Font PillFont(double scale) { return new Font("Consolas", (float)(16 * scale), FontStyle.Regular, GraphicsUnit.Pixel); }
    }

    /// <summary>A click-through, never-focused window with per-pixel transparency, one per display.</summary>
    internal sealed class OverlayWindow : Form
    {
        public OverlayWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "HacKey overlay";
            AutoScaleMode = AutoScaleMode.None;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                // layered, transparent to the mouse, top-most, no taskbar button, never activated
                p.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x80 | 0x08000000;
                return p;
            }
        }

        public void Present(Bitmap bitmap, System.Drawing.Point at)
        {
            var screenDc = Native.GetDC(IntPtr.Zero);
            var memory = Native.CreateCompatibleDC(screenDc);
            var handle = bitmap.GetHbitmap(Color.FromArgb(0));
            var old = Native.SelectObject(memory, handle);
            var destination = new Native.POINT { X = at.X, Y = at.Y };
            var size = new Native.SIZE { Width = bitmap.Width, Height = bitmap.Height };
            var source = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 };
            Native.UpdateLayeredWindow(Handle, screenDc, ref destination, ref size, memory, ref source, 0, ref blend, 2);
            Native.SelectObject(memory, old);
            Native.DeleteObject(handle);
            Native.DeleteDC(memory);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
            // Shown without activating, and back above any menu that opened since.
            Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x40);
        }
    }

    /// <summary>
    /// Draws on a thread of its own. The keyboard hook's thread must never wait for drawing: Windows lets keys
    /// past a hook that is slow to answer, and may silently drop it.
    /// </summary>
    internal sealed class Overlay
    {
        private readonly List<OverlayWindow> _windows = new List<OverlayWindow>();
        private Control _thread;
        private volatile int _latest;

        public Overlay()
        {
            var ready = new ManualResetEvent(false);
            var thread = new Thread(() =>
            {
                _thread = new Control();
                var handle = _thread.Handle;
                ready.Set();
                Application.Run();
            }) { IsBackground = true, Name = "overlay" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.WaitOne();
        }

        /// <summary>Only the newest request is drawn: typing fast must not queue up pictures nobody will see.</summary>
        private void Post(Action draw)
        {
            int mine = ++_latest;
            _thread.BeginInvoke((Action)(() =>
            {
                if (mine != _latest) return;
                try { draw(); }
                catch (Exception error) { Log.Line("overlay: " + error); }
            }));
        }

        public void Show(IList<Badge> badges, string query, bool darkTheme, float fontSize)
        {
            Post(() => Draw(badges, query, darkTheme, fontSize));
        }

        public void Hide() { Post(() => { foreach (var window in _windows) window.Hide(); }); }

        private void Draw(IList<Badge> badges, string query, bool darkTheme, float fontSize)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var screens = Screen.AllScreens;
            while (_windows.Count < screens.Length) _windows.Add(new OverlayWindow());
            // The typed text is shown once, on the screen being worked on.
            var focused = badges.FirstOrDefault(b => b.Focused);
            Native.POINT cursor;
            Native.GetCursorPos(out cursor);
            var at = focused != null ? new System.Drawing.Point((int)focused.Frame.MidX, (int)focused.Frame.MidY) : new System.Drawing.Point(cursor.X, cursor.Y);
            int active = Math.Max(0, Array.FindIndex(screens, s => s.Bounds.Contains(at)));
            for (int i = 0; i < _windows.Count; i++)
            {
                if (i >= screens.Length) { _windows[i].Hide(); continue; }
                var b = screens[i].Bounds;
                var screen = new Rect(b.X, b.Y, b.Width, b.Height);
                var mine = badges.Where(x => screen.Contains(x.Frame.Center)).ToList();
                var text = i == active ? query : "";
                if (mine.Count == 0 && text.Length == 0) { _windows[i].Hide(); continue; }
                Render(_windows[i], b, screen, mine, text, darkTheme, fontSize);
            }
            if (watch.ElapsedMilliseconds > 100) Log.Line("slow draw: " + watch.ElapsedMilliseconds + "ms for " + badges.Count + " badges");
        }

        private static void Render(OverlayWindow window, Rectangle b, Rect screen, IList<Badge> badges, string query, bool darkTheme, float fontSize)
        {
            double scale = Native.ScaleAt(b.X + b.Width / 2, b.Y + b.Height / 2);
            using (var font = Painter.BadgeFont(fontSize, scale))
            using (var pillFont = Painter.PillFont(scale))
            {
                List<Rect> rects;
                RectangleF pill = RectangleF.Empty, ring = RectangleF.Empty;
                using (var probe = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(probe))
                {
                    rects = Painter.Layout(g, font, badges, screen, scale);
                    if (query.Length > 0) pill = Painter.PillRect(g, pillFont, query, new SizeF(b.Width, b.Height), scale);
                }
                var focused = badges.FirstOrDefault(x => x.Focused);
                // A ring around the highlighted element itself, skipped for huge areas like a whole window.
                if (focused != null && focused.Frame.Area < screen.Area / 4)
                    ring = RectangleF.Inflate(new RectangleF((float)(focused.Frame.X - screen.X), (float)(focused.Frame.Y - screen.Y), (float)focused.Frame.Width, (float)focused.Frame.Height), 2, 2);

                var parts = rects.Select(r => new RectangleF((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height)).ToList();
                if (!pill.IsEmpty) parts.Add(pill);
                if (!ring.IsEmpty) parts.Add(ring);
                if (parts.Count == 0) { window.Hide(); return; }
                // Only the part of the screen that has something on it: a full 4K bitmap per keystroke is slow.
                var union = parts.Aggregate(RectangleF.Union);
                union.Inflate((float)(8 * scale), (float)(8 * scale));
                var area = Rectangle.Intersect(Rectangle.Round(union), new Rectangle(0, 0, b.Width, b.Height));
                if (area.Width <= 0 || area.Height <= 0) { window.Hide(); return; }
                using (var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb))
                {
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.TranslateTransform(-area.X, -area.Y);
                        if (!ring.IsEmpty) Painter.Ring(g, ring, scale);
                        for (int i = 0; i < badges.Count; i++)
                        {
                            var r = rects[i];
                            Painter.Draw(g, font, badges[i], new RectangleF((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height), darkTheme, scale);
                        }
                        if (!pill.IsEmpty) Painter.Pill(g, pillFont, query, pill, darkTheme, scale);
                    }
                    window.Present(bitmap, new System.Drawing.Point(b.X + area.X, b.Y + area.Y));
                }
            }
        }
    }
}
