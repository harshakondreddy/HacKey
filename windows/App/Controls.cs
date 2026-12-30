using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HacKey
{
    /// <summary>The Windows 11 (Fluent) look: fonts, accent, rounded shapes and the colours of one theme.</summary>
    internal sealed class Theme
    {
        public readonly bool Dark, Contrast;
        public readonly Color Back, Card, Stroke, Control, ControlHover, ControlStroke, Text, Faint, Accent, OnAccent;

        public Theme(bool dark)
        {
            Dark = dark;
            Contrast = SystemInformation.HighContrast;
            if (Contrast)
            {
                Back = Card = Control = SystemColors.Window;
                ControlHover = SystemColors.Window;
                Stroke = ControlStroke = Text = Faint = SystemColors.WindowText;
                Accent = SystemColors.Highlight;
                OnAccent = SystemColors.HighlightText;
                return;
            }
            Back = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
            Card = dark ? Color.FromArgb(43, 43, 43) : Color.FromArgb(251, 251, 251);
            Stroke = dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(229, 229, 229);
            Control = dark ? Color.FromArgb(55, 55, 55) : Color.White;
            ControlHover = dark ? Color.FromArgb(62, 62, 62) : Color.FromArgb(246, 246, 246);
            ControlStroke = dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(209, 209, 209);
            Text = dark ? Color.White : Color.FromArgb(26, 26, 26);
            Faint = dark ? Color.FromArgb(197, 197, 197) : Color.FromArgb(93, 93, 93);
            // Windows uses a darker shade of the accent on light backgrounds and a lighter one on dark.
            Accent = AccentShade(dark ? 1 : 4) ?? (dark ? Color.FromArgb(76, 194, 255) : Color.FromArgb(0, 103, 192));
            OnAccent = dark ? Color.Black : Color.White;
        }

        /// <summary>The person's accent colour: eight shades from light to dark, four bytes each.</summary>
        private static Color? AccentShade(int index)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    var shades = key == null ? null : key.GetValue("AccentPalette") as byte[];
                    if (shades == null || shades.Length < 32) return null;
                    return Color.FromArgb(shades[index * 4], shades[index * 4 + 1], shades[index * 4 + 2]);
                }
            }
            catch (Exception error) when (error is System.Security.SecurityException || error is UnauthorizedAccessException || error is System.IO.IOException) { return null; }
        }

        private static readonly HashSet<string> Installed = new HashSet<string>(new InstalledFontCollection().Families.Select(f => f.Name));

        public static readonly string TextFont = Installed.Contains("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
        public static readonly string IconFont = Installed.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

        public static GraphicsPath Round(RectangleF r, float radius)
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

        public static void Box(Graphics g, RectangleF r, float radius, Color fill, Color stroke, float width = 1)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(r, radius))
            {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (var pen = new Pen(stroke, width)) g.DrawPath(pen, path);
            }
        }

        /// <summary>Windows 11 rounds the corners of a window that asks; earlier versions ignore it.</summary>
        public static void RoundWindow(IntPtr window)
        {
            int round = 2;
            Native.DwmSetWindowAttribute(window, 33, ref round, sizeof(int));
        }
    }

    /// <summary>An on/off switch that is still a check box to screen readers and keyboards.</summary>
    internal sealed class Switch : CheckBox
    {
        public Theme Theme;

        public Switch() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            // Off is an outline with a small grey knob; on is filled with the accent.
            Theme.Box(g, r, r.Height / 2, Checked ? Theme.Accent : BackColor, Checked ? Theme.Accent : Theme.Faint);
            float knob = r.Height - (Checked ? 6 : 8), inset = (r.Height - knob) / 2;
            using (var brush = new SolidBrush(Checked ? Theme.OnAccent : Theme.Faint))
                g.FillEllipse(brush, Checked ? r.Right - knob - inset : r.X + inset, r.Y + inset, knob, knob);
            if (Focused && ShowFocusCues)
                using (var path = Theme.Round(RectangleF.Inflate(r, 1, 1), r.Height / 2 + 1))
                using (var pen = new Pen(Theme.Text, 1)) g.DrawPath(pen, path);
        }
    }

    /// <summary>A rounded button. Its BackColor is what lies behind it.</summary>
    internal sealed class RoundButton : Button
    {
        private readonly Theme _theme;
        private readonly float _radius;
        private bool _over;

        public RoundButton(Theme theme, float radius)
        {
            _theme = theme;
            _radius = radius;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            Theme.Box(g, r, _radius, _over ? _theme.ControlHover : _theme.Control, _over && _theme.Contrast ? _theme.Accent : _theme.ControlStroke);
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            // A long shortcut gets smaller letters before it gets cut.
            if (TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPrefix).Width <= Width - 6)
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, _theme.Text, flags);
            else
                using (var small = new Font(Font.FontFamily, Font.Size * 0.78f, Font.Style, Font.Unit))
                    TextRenderer.DrawText(g, Text, small, ClientRectangle, _theme.Text, flags);
            if (Focused && ShowFocusCues)
                using (var path = Theme.Round(RectangleF.Inflate(r, -2, -2), _radius))
                using (var pen = new Pen(_theme.Text, 1)) g.DrawPath(pen, path);
        }
    }

    /// <summary>One part of the Appearance bar: a radio button that looks like the Mac's segmented control.</summary>
    internal sealed class Segment : RadioButton
    {
        private readonly Theme _theme;

        public Segment(Theme theme)
        {
            _theme = theme;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            if (Checked) Theme.Box(g, r, Height / 6f, _theme.Contrast ? _theme.Accent : _theme.Control, _theme.ControlStroke);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Checked && _theme.Contrast ? _theme.OnAccent : _theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues)
                using (var path = Theme.Round(RectangleF.Inflate(r, -2, -2), Height / 6f))
                using (var pen = new Pen(_theme.Text, 1)) g.DrawPath(pen, path);
        }
    }

    /// <summary>A drop-down list whose closed face is drawn rounded, with a chevron. The list itself is Windows'.</summary>
    internal sealed class Drop : ComboBox
    {
        private readonly Theme _theme;
        private readonly float _radius;

        public Drop(Theme theme, float radius)
        {
            _theme = theme;
            _radius = radius;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            BackColor = theme.Control;
            ForeColor = theme.Text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public Color Behind;

        /// <summary>Over a closed list the wheel scrolls the panel: it must not change a setting on the way past.</summary>
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (DroppedDown) { base.OnMouseWheel(e); return; }
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            var page = Parent as ScrollableControl;
            if (page != null) page.AutoScrollPosition = new Point(0, -page.AutoScrollPosition.Y - e.Delta);
        }

        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Behind);
            var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            Theme.Box(g, r, _radius, _theme.Control, _theme.ControlStroke);
            // Narrow margins: "I J K L (arrow layout)" has to fit.
            int arrow = Height * 3 / 4, left = Height / 4;
            TextRenderer.DrawText(g, SelectedIndex < 0 ? "" : Items[SelectedIndex].ToString(), Font,
                new Rectangle(left, 0, Width - arrow - left, Height), _theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            float x = Width - arrow / 2f - 2, y = Height / 2f - 1, wing = Height / 7f;
            using (var pen = new Pen(_theme.Faint, Math.Max(1f, Height / 20f)))
                g.DrawLines(pen, new[] { new PointF(x - wing, y - wing / 2), new PointF(x, y + wing / 2), new PointF(x + wing, y - wing / 2) });
            if (Focused && ShowFocusCues)
                using (var path = Theme.Round(RectangleF.Inflate(r, -2, -2), _radius))
                using (var pen = new Pen(_theme.Text, 1)) g.DrawPath(pen, path);
        }
    }

    /// <summary>The rounded box behind a section's rows, with the rows' icons, as on the Mac.</summary>
    internal sealed class Card : System.Windows.Forms.Panel
    {
        private readonly Theme _theme;
        private readonly double _scale;
        private readonly List<KeyValuePair<int, string>> _icons;

        public Card(Theme theme, double scale, List<KeyValuePair<int, string>> icons)
        {
            _theme = theme;
            _scale = scale;
            _icons = icons;
            BackColor = theme.Back;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Box(g, new RectangleF(0, 0, Width - 1, Height - 1), (float)(8 * _scale), _theme.Card, _theme.Stroke);
            float side = (float)(22 * _scale);
            using (var font = new Font(Theme.IconFont, (float)(12 * _scale), GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(_theme.OnAccent))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                foreach (var icon in _icons)
                {
                    var r = new RectangleF((float)(10 * _scale), icon.Key, side, side);
                    Theme.Box(g, r, (float)(5 * _scale), _theme.Accent, _theme.Accent);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(icon.Value, font, brush, r, format);
                }
        }
    }

    /// <summary>The tray menu in the same colours as the panel.</summary>
    internal sealed class MenuLook : ToolStripRenderer
    {
        private readonly Theme _theme;

        public MenuLook(Theme theme) { _theme = theme; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(_theme.Card); }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(_theme.Stroke)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            var fill = _theme.Contrast ? _theme.Accent : _theme.ControlHover;
            Theme.Box(e.Graphics, new RectangleF(4, 1, e.Item.Width - 9, e.Item.Height - 3), 4, fill, fill);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected && _theme.Contrast ? _theme.OnAccent : _theme.Text;
            base.OnRenderItemText(e);
        }
    }
}
