using System;
using System.Collections.Generic;
using System.Linq;

namespace HacKey.Core
{
    public struct Point
    {
        public double X, Y;
        public Point(double x, double y) { X = x; Y = y; }
    }

    public struct Rect
    {
        public double X, Y, Width, Height;
        public Rect(double x, double y, double width, double height) { X = x; Y = y; Width = width; Height = height; }
        public double MaxX { get { return X + Width; } }
        public double MaxY { get { return Y + Height; } }
        public double MidX { get { return X + Width / 2; } }
        public double MidY { get { return Y + Height / 2; } }
        public double Area { get { return Width > 0 && Height > 0 ? Width * Height : 0; } }
        public Point Center { get { return new Point(MidX, MidY); } }
        public bool Contains(Point p) { return p.X >= X && p.X < MaxX && p.Y >= Y && p.Y < MaxY; }
        public bool Intersects(Rect o) { return o.X < MaxX && X < o.MaxX && o.Y < MaxY && Y < o.MaxY; }
        public Rect Intersect(Rect o)
        {
            double x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
            double w = Math.Min(MaxX, o.MaxX) - x, h = Math.Min(MaxY, o.MaxY) - y;
            return w > 0 && h > 0 ? new Rect(x, y, w, h) : new Rect(x, y, 0, 0);
        }
        public Rect Inflate(double d) { return new Rect(X - d, Y - d, Width + 2 * d, Height + 2 * d); }
        public override string ToString() { return string.Format("{0},{1} {2}x{3}", (int)X, (int)Y, (int)Width, (int)Height); }
    }

    /// <summary>One thing that can be labelled.</summary>
    public struct Spot
    {
        public string Title, Role;
        public Rect Frame;
        public Spot(string title, string role, Rect frame) { Title = title ?? ""; Role = role ?? ""; Frame = frame; }
    }

    public static class Geometry
    {
        /// <summary>Where a badge is centred so that it hides as little of its element as possible.</summary>
        public static Point BadgeAnchor(Rect element, double badgeWidth, double badgeHeight, double scale = 1)
        {
            // A line of text (file name, menu item, list row): just left of where it starts.
            // Bare text such as a link has no padding to sit on: end right where the letters begin.
            if (element.Width >= 80 * scale && element.Height <= 36 * scale)
                return new Point(element.X + (element.Height <= 16 * scale ? 0 : 5 * scale) - badgeWidth / 2, element.MidY);
            // A large button, card or field: its top-left corner.
            if (element.Width >= 80 * scale)
                return new Point(element.X + 6 * scale, element.Y + Math.Min(element.Height / 2, 14 * scale));
            // A big enough button or icon: along its bottom edge, under the glyph. A small one: straddling that edge.
            bool tall = element.Height >= badgeHeight * 2 + 4 * scale;
            return new Point(element.MidX, tall ? element.MaxY - badgeHeight / 2 : element.MaxY);
        }

        /// <summary>Keeps a badge centred on the anchor fully inside a screen of the given size.</summary>
        public static Rect BadgeRect(Point anchor, double width, double height, double boundsWidth, double boundsHeight)
        {
            double x = Math.Min(Math.Max(anchor.X - width / 2, 0), Math.Max(boundsWidth - width, 0));
            double y = Math.Min(Math.Max(anchor.Y - height / 2, 0), Math.Max(boundsHeight - height, 0));
            return new Rect(x, y, width, height);
        }

        /// <summary>
        /// The nearest free place for a badge: sideways along its row, else a row or two up, and only then one down: a
        /// badge pushed onto the next row looks like it belongs to that row. A moved badge never lands on anything in
        /// <paramref name="keepClear"/> (menu names). Stays where it is if nowhere close is free.
        /// </summary>
        public static Rect StepAside(Rect rect, IList<Rect> placed, double boundsWidth, double boundsHeight, IList<Rect> keepClear = null)
        {
            if (!placed.Any(rect.Intersects)) return rect;
            foreach (var y in new[] { 0, -1, -2, 1 }.Select(rows => rect.Y + rows * (rect.Height + 1)))
            {
                if (y < 0 || y + rect.Height > boundsHeight) continue;
                var row = new Rect(0, y, boundsWidth, rect.Height);
                var best = placed.Where(row.Intersects)
                    .SelectMany(p => new[] { p.MaxX + 1, p.X - rect.Width - 1 })
                    .Concat(new[] { rect.X })
                    .Where(x => x >= 0 && x + rect.Width <= boundsWidth && Math.Abs(x - rect.X) <= rect.Width * 3)
                    .OrderBy(x => Math.Abs(x - rect.X))
                    .Select(x => new Rect(x, y, rect.Width, rect.Height))
                    .Where(candidate => !placed.Any(candidate.Intersects) && (keepClear == null || !keepClear.Any(candidate.Intersects)))
                    .ToList();
                if (best.Count > 0) return best[0];
            }
            return rect;
        }

        private static bool Near(Rect a, Rect b, double tolerance)
        {
            return Math.Abs(a.MidX - b.MidX) <= tolerance && Math.Abs(a.MidY - b.MidY) <= tolerance;
        }

        /// <summary>Drops targets within tolerance of an earlier one of the same role.</summary>
        public static List<T> Unique<T>(IList<T> list, Func<T, Spot> spot, double tolerance = 3)
        {
            var kept = new List<T>();
            foreach (var item in list)
            {
                var s = spot(item);
                if (!kept.Any(k => spot(k).Role == s.Role && Near(spot(k).Frame, s.Frame, tolerance))) kept.Add(item);
            }
            return kept;
        }

        /// <summary>Drops a group, text or image that only repeats a same-named control at the same spot.</summary>
        public static List<T> WithoutGroupEchoes<T>(IList<T> list, Func<T, Spot> spot, double tolerance = 3)
        {
            Func<string, bool> weak = role => role == "Group" || role == "Text" || role == "Image" || role == "Custom" || role == "Pane";
            return list.Where(item =>
            {
                var s = spot(item);
                return !weak(s.Role) || !list.Any(o => !weak(spot(o).Role) && spot(o).Title == s.Title && Near(spot(o).Frame, s.Frame, tolerance));
            }).ToList();
        }

        /// <summary>Drops a row or group when the thing that opens it sits inside, so a file gets one badge.</summary>
        public static List<T> WithoutCoveringRows<T>(IList<T> list, Func<T, Spot> spot, params string[] inner)
        {
            return list.Where(item =>
            {
                var s = spot(item);
                if (s.Role != "Row" && s.Role != "TreeRow" && s.Role != "Group") return true;
                return !list.Any(o => inner.Contains(spot(o).Role) && s.Frame.Contains(spot(o).Frame.Center));
            }).ToList();
        }

        /// <summary>
        /// Drops a target that merely repeats the name of the row around it (Explorer's "Name" cell, a sidebar's
        /// button). Buttons with their own name, such as a row's "Details" button, are kept.
        /// </summary>
        public static List<T> WithoutEchoes<T>(IList<T> list, Func<T, Spot> spot)
        {
            var rows = list.Select(spot).Where(s => s.Role == "Row" || s.Role == "TreeRow" || s.Role == "Openable").ToList();
            return list.Where(item =>
            {
                var s = spot(item);
                if (s.Role == "Row" || s.Role == "TreeRow" || s.Role == "Openable" || s.Title.Length == 0) return true;
                return !rows.Any(r => r.Frame.Contains(s.Frame.Center) && r.Title.StartsWith(s.Title, StringComparison.OrdinalIgnoreCase));
            }).ToList();
        }

        /// <summary>Top-to-bottom, then left-to-right, so labels are predictable.</summary>
        public static List<T> ReadingOrder<T>(IList<T> list, Func<T, Spot> spot, double rowHeight = 12)
        {
            return list.OrderBy(i => Math.Floor(spot(i).Frame.MidY / rowHeight)).ThenBy(i => spot(i).Frame.MidX).ToList();
        }

        /// <summary>Biggest first, dropping the same pane reported twice. At most ten.</summary>
        public static List<T> ScrollAreas<T>(IList<T> list, Func<T, Rect> frame)
        {
            var kept = new List<T>();
            foreach (var area in list.OrderByDescending(a => frame(a).Area))
            {
                var r = frame(area);
                bool echo = kept.Any(k =>
                {
                    var overlap = r.Intersect(frame(k)).Area;
                    return overlap >= 0.85 * r.Area && r.Area >= 0.6 * frame(k).Area;
                });
                if (!echo) kept.Add(area);
                if (kept.Count == 10) break;
            }
            return kept;
        }
    }
}
