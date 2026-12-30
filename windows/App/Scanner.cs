using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using HacKey.Core;
using Interop.UIAutomationClient;

namespace HacKey
{
    internal sealed class Target
    {
        public IUIAutomationElement Element;
        public Spot Spot;
        public string Label = "";
        public IntPtr Window;
        public string Key { get { return Spot.Role + "|" + Spot.Title + "|" + (int)Spot.Frame.MidX + "," + (int)Spot.Frame.MidY; } }
    }

    /// <summary>Reads UI Automation on its own thread: a hung app must never stall the keyboard.</summary>
    internal sealed class Scanner
    {
        private const int Name = 30005, ControlType = 30003, Bounds = 30001, Offscreen = 30022, Enabled = 30010, ClassName = 30012,
            AutomationId = 30011, InvokeAvailable = 30031, ToggleAvailable = 30041, SelectAvailable = 30036, ExpandAvailable = 30028, ScrollAvailable = 30034;
        private const int Button = 50000, CheckBox = 50002, ComboBox = 50003, Edit = 50004, Hyperlink = 50005, Image = 50006, ListItem = 50007,
            Menu = 50009, MenuBar = 50010, MenuItem = 50011, RadioButton = 50013, ScrollBar = 50014, Slider = 50015, Spinner = 50016,
            TabItem = 50019, Text = 50020, TreeItem = 50024, Custom = 50025, Group = 50026, DataItem = 50029, Document = 50030,
            SplitButton = 50031, Window = 50032, Pane = 50033, HeaderItem = 50035;

        private readonly BlockingCollection<Action> _work = new BlockingCollection<Action>();
        private IUIAutomation _automation;
        private IUIAutomationCacheRequest _cache;
        private IUIAutomationCondition _clickable, _scrollable;
        public volatile int Wanted;

        public Scanner()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "scan" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Post(Action action) { _work.Add(action); }

        private void Run()
        {
            foreach (var action in _work.GetConsumingEnumerable())
            {
                try { action(); }
                catch (Exception error) { Log.Line("scan thread: " + error); }
            }
        }

        private void Ready()
        {
            if (_automation != null) return;
            _automation = new CUIAutomation8();
            var timeouts = _automation as IUIAutomation2;
            if (timeouts != null) { timeouts.ConnectionTimeout = 1500; timeouts.TransactionTimeout = 2500; }
            _cache = _automation.CreateCacheRequest();
            foreach (var property in new[] { Name, ControlType, Bounds, Offscreen, Enabled, ClassName, AutomationId, InvokeAvailable, ToggleAvailable, SelectAvailable, ExpandAvailable })
                _cache.AddProperty(property);

            var kinds = new[] { Button, CheckBox, ComboBox, Edit, Hyperlink, ListItem, MenuItem, RadioButton, Slider, Spinner, TabItem, TreeItem, DataItem, SplitButton, HeaderItem }
                .Select(type => _automation.CreatePropertyCondition(ControlType, type)).ToList();
            foreach (var pattern in new[] { InvokeAvailable, ToggleAvailable, SelectAvailable, ExpandAvailable })
                kinds.Add(_automation.CreatePropertyCondition(pattern, true));
            var shown = _automation.CreatePropertyCondition(Offscreen, false);
            _clickable = _automation.CreateAndCondition(shown, _automation.CreateAndCondition(
                _automation.CreatePropertyCondition(Enabled, true), _automation.CreateOrConditionFromArray(kinds.ToArray())));
            _scrollable = _automation.CreateAndCondition(shown, _automation.CreatePropertyCondition(ScrollAvailable, true));
        }

        /// <summary>Loads UI Automation before the first shortcut press.</summary>
        public void WarmUp() { Post(Ready); }

        private sealed class Found
        {
            public Target Target;
            public int Type;
            public string Class, Id;
        }

        private static Rect ToRect(tagRECT r) { return new Rect(r.left, r.top, r.right - r.left, r.bottom - r.top); }

        // Windows that answered too slowly, and until when to believe it.
        private readonly Dictionary<IntPtr, DateTime> _slow = new Dictionary<IntPtr, DateTime>();

        /// <summary>One window being read on a thread of its own: a UI Automation call cannot be called off.</summary>
        private sealed class Reading
        {
            public Thread Thread;
            public List<Found> Answer;
        }

        private Reading Start(IntPtr window, IUIAutomationCondition condition)
        {
            var reading = new Reading();
            reading.Thread = new Thread(() => reading.Answer = ReadAll(window, condition)) { IsBackground = true };
            reading.Thread.SetApartmentState(ApartmentState.MTA);
            reading.Thread.Start();
            return reading;
        }

        private bool KnownSlow(IntPtr window)
        {
            DateTime until;
            return _slow.TryGetValue(window, out until) && until >= DateTime.UtcNow;
        }

        private void MarkSlow(IntPtr window)
        {
            Log.Line("slow window, reading its parts: " + Native.ClassOf(window));
            _slow[window] = DateTime.UtcNow.AddMinutes(10);
        }

        /// <summary>
        /// Everything in a window that matches. A window can take minutes (the Services console on Server 2025
        /// reports some 190,000 elements), and waiting for it would hold up labels everywhere else: it is then
        /// read part by part, leaving out the part that stays slow.
        /// </summary>
        private List<Found> Query(IntPtr window, IUIAutomationCondition condition)
        {
            Reading whole = null;
            if (!KnownSlow(window))
            {
                whole = Start(window, condition);
                if (whole.Thread.Join(4000))
                {
                    if (whole.Answer != null) return whole.Answer;
                    whole = null;
                }
                else MarkSlow(window);
            }
            var found = Parts(window, condition);
            // The whole answer may have arrived meanwhile; and with nothing from the parts (one large web page,
            // say) it is worth waiting for: better late than nothing.
            if (whole != null && whole.Thread.Join(found.Count == 0 ? 15000 : 0) && whole.Answer != null)
            {
                _slow.Remove(window);
                return whole.Answer;
            }
            // The rest of HacKey goes by the window asked about: a desktop icon still opens on a double-click.
            foreach (var f in found) f.Target.Window = window;
            return found;
        }

        /// <summary>The windows inside this one, read side by side.</summary>
        private List<Found> Parts(IntPtr window, IUIAutomationCondition condition)
        {
            var parts = Native.Children(window).Select(child => new { child, reading = KnownSlow(child) ? null : Start(child, condition) }).ToList();
            var watch = Stopwatch.StartNew();
            var found = new List<Found>();
            foreach (var part in parts)
            {
                var finished = part.reading != null && part.reading.Thread.Join((int)Math.Max(0, 700 - watch.ElapsedMilliseconds));
                if (finished && part.reading.Answer != null)
                {
                    found.AddRange(part.reading.Answer);
                    continue;
                }
                if (part.reading != null && !finished) MarkSlow(part.child);
                found.AddRange(Parts(part.child, condition));
            }
            return found;
        }

        /// <returns>Null when the window could not be read as a whole.</returns>
        private List<Found> ReadAll(IntPtr window, IUIAutomationCondition condition)
        {
            var found = new List<Found>();
            try
            {
                var root = _automation.ElementFromHandle(window);
                var array = root.FindAllBuildCache(Interop.UIAutomationClient.TreeScope.TreeScope_Descendants, condition, _cache);
                for (int i = 0; array != null && i < array.Length && i < 3000; i++)
                {
                    var element = array.GetElement(i);
                    try
                    {
                        found.Add(new Found
                        {
                            Type = element.CachedControlType,
                            Class = element.CachedClassName ?? "",
                            Id = element.CachedAutomationId ?? "",
                            Target = new Target { Element = element, Window = window, Spot = new Spot(element.CachedName, "", ToRect(element.CachedBoundingRectangle)) },
                        });
                    }
                    catch (COMException) { }
                }
            }
            catch (COMException error)
            {
                Log.Line("query " + Native.ClassOf(window) + ": " + error.Message);
                if (found.Count == 0) return null;
            }
            catch (ArgumentException) { }
            // The window closed while it was being read.
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch (TimeoutException) { Log.Line("query timed out: " + Native.ClassOf(window)); }
            // Anything else from a program's accessibility code must not take HacKey down from this thread.
            catch (Exception error) { Log.Line("query " + Native.ClassOf(window) + ": " + error.Message); }
            return found;
        }

        private int ParentType(IUIAutomationElement element)
        {
            try
            {
                var parent = _automation.ControlViewWalker.GetParentElement(element);
                return parent == null ? 0 : parent.CurrentControlType;
            }
            catch (COMException) { return 0; }
        }

        private static string RoleOf(Found f)
        {
            switch (f.Type)
            {
                case Button: case SplitButton: return "Button";
                case CheckBox: return "CheckBox";
                case ComboBox: return "ComboBox";
                case Edit: return "Edit";
                case Hyperlink: return "Hyperlink";
                case Image: return "Image";
                // Files in Explorer, file dialogs and on the desktop open on a double-click.
                case ListItem: return f.Class == "UIItem" || Native.ClassOf(f.Target.Window) == "Progman" || Native.ClassOf(f.Target.Window) == "WorkerW" ? Item.Openable : "Row";
                case MenuItem: return "MenuItem";
                case RadioButton: return "RadioButton";
                case Slider: return "Slider";
                case Spinner: return "Spinner";
                case TabItem: return "TabItem";
                case TreeItem: return "TreeRow";
                case DataItem: return "Row";
                case HeaderItem: return "HeaderItem";
                case Group: return "Group";
                case Text: return "Text";
                case Pane: return "Pane";
                case Custom: return "Custom";
                case Document: return "Document";
                default: return "Other";
            }
        }

        private static readonly string[] ScrollParts = { "UpButton", "DownButton", "UpPageButton", "DownPageButton", "LeftButton", "RightButton", "LeftPageButton", "RightPageButton" };

        /// <summary>Is a click at the centre going to land in this window (or one of its own pop-ups)?</summary>
        private static bool Uncovered(Rect frame, IntPtr window)
        {
            var hit = Native.WindowFromPoint(new Native.POINT { X = (int)frame.MidX, Y = (int)frame.MidY });
            if (hit == IntPtr.Zero) return false;
            var top = Native.GetAncestor(hit, 2);
            if (top == window) return true;
            // Our own panel never counts, and never hides anything from a scan.
            return Native.ProcessOf(top) == Native.ProcessOf(window);
        }

        private List<Target> Collect(IntPtr window, bool clip, Func<string, bool> keepRole = null)
        {
            var bounds = Native.Bounds(window);
            var screens = Screen.AllScreens.Select(s => new Rect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToList();
            var kept = new List<Target>();
            int texts = 0, rows = 0;
            var watch = Stopwatch.StartNew();
            Log.Line("reading " + Native.ClassOf(window));
            foreach (var f in Query(window, _clickable))
            {
                var t = f.Target;
                var frame = t.Spot.Frame;
                if (f.Type == ScrollBar || f.Type == Window || f.Type == MenuBar || f.Type == Menu) continue;
                if (frame.Width <= 4 || frame.Height <= 4) continue;
                // Explorer's cells repeat what their row already offers.
                if (f.Class == "UIProperty") continue;
                if (!screens.Any(s => s.Contains(frame.Center))) continue;
                if (clip && !bounds.Contains(frame.Center)) continue;
                if (clip && frame.Area > bounds.Area * 0.65) continue;
                if (f.Type == Button && ScrollParts.Contains(f.Id) && ParentType(t.Element) == ScrollBar) continue;
                if (!Uncovered(frame, window)) continue;
                var role = RoleOf(f);
                if (role == "MenuItem" && ParentType(t.Element) == MenuBar) role = "MenuBarItem";
                // A drop-down reports its chosen value as a list item inside it: the box already has a badge.
                // Looking up a parent is a call into the other program, so only for the first few rows.
                if (role == "Row" && rows++ < 30 && ParentType(t.Element) == ComboBox) continue;
                // Only a drop-down you can type into ends continuous mode.
                if (role == "ComboBox" && !CanType(t.Element)) role = "PopUp";
                if (keepRole != null && !keepRole(role)) continue;
                var title = t.Spot.Title;
                if (title.Length == 0 && texts < 30)
                {
                    texts++;
                    title = TextInside(t.Element);
                }
                t.Spot = new Spot(title, role, frame);
                kept.Add(t);
            }
            Log.Line("window " + Native.ClassOf(window) + ": " + kept.Count + " in " + watch.ElapsedMilliseconds + "ms");
            return kept;
        }

        private bool CanType(IUIAutomationElement element)
        {
            try
            {
                if (element.FindFirst(Interop.UIAutomationClient.TreeScope.TreeScope_Children, _automation.CreatePropertyCondition(ControlType, Edit)) != null) return true;
                // Has a value, and it can be written.
                object hasValue = element.GetCurrentPropertyValue(30043), readOnly = element.GetCurrentPropertyValue(30046);
                return true.Equals(hasValue) && !true.Equals(readOnly);
            }
            catch (COMException) { return true; }
            catch (TimeoutException) { return true; }
        }

        private string TextInside(IUIAutomationElement element)
        {
            try
            {
                var text = element.FindFirst(Interop.UIAutomationClient.TreeScope.TreeScope_Descendants, _automation.CreatePropertyCondition(ControlType, Text));
                return text == null ? "" : text.CurrentName ?? "";
            }
            catch (COMException) { return ""; }
            catch (TimeoutException) { return ""; }
        }

        private static readonly string[] Taskbars = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland" };

        public static bool IsShell(IntPtr window) { return Taskbars.Contains(Native.ClassOf(window)); }
        private static bool IsDesktop(IntPtr window) { var c = Native.ClassOf(window); return c == "Progman" || c == "WorkerW"; }

        /// <summary>Pop-ups in front of the app: menus, drop-down lists, flyouts.</summary>
        private static List<IntPtr> Popups(IntPtr foreground, List<IntPtr> windows)
        {
            var own = Process.GetCurrentProcess().Id;
            var process = Native.ProcessOf(foreground);
            var popups = new List<IntPtr>();
            foreach (var window in windows)
            {
                if (window == foreground) break;
                var id = Native.ProcessOf(window);
                if (id == own || id != process) continue;
                var bounds = Native.Bounds(window);
                if (bounds.Width < 8 || bounds.Height < 8 || IsShell(window)) continue;
                if ((Native.GetWindowLong(window, -16) & unchecked((int)0x80000000)) == 0) continue; // WS_POPUP
                popups.Add(window);
            }
            return popups;
        }

        public List<Target> Scan(int maxTargets, bool menuExpected, out int windowCount)
        {
            Ready();
            var windows = Native.Windows();
            var foreground = Native.GetForegroundWindow();
            var menus = windows.Where(w => Native.ClassOf(w) == "#32768").ToList();
            var found = new List<Target>();
            windowCount = 0;

            // An open menu takes the keyboard: label its items only.
            if (menus.Count > 0)
            {
                windowCount = menus.Count;
                foreach (var menu in menus) found.AddRange(Collect(menu, false, r => r == "MenuItem"));
                if (found.Count > 0) return Finish(found);
            }

            if (foreground != IntPtr.Zero && !IsShell(foreground))
            {
                var popups = Popups(foreground, windows);
                var inPopups = popups.SelectMany(w => Collect(w, false)).ToList();
                if (inPopups.Any(t => t.Spot.Role == "MenuItem")) return Finish(inPopups.Where(t => t.Spot.Role == "MenuItem").ToList());
                windowCount += 1 + popups.Count;
                var main = Collect(foreground, !IsDesktop(foreground));
                // Web pages use menu-item roles for ordinary navigation, so those only take over right after a right-click.
                if (menuExpected)
                {
                    var items = main.Where(t => t.Spot.Role == "MenuItem").ToList();
                    if (items.Count > 0) return Finish(items);
                }
                found.AddRange(inPopups);
                found.AddRange(main);
            }
            found = Tidy(found).Take(maxTargets).ToList();

            foreach (var bar in windows.Where(IsShell))
            {
                windowCount++;
                var items = Collect(bar, false);
                foreach (var item in items) item.Spot = new Spot(item.Spot.Title, "TaskbarItem", item.Spot.Frame);
                found.AddRange(items);
            }
            return Finish(found);
        }

        private static List<Target> Tidy(List<Target> list)
        {
            Func<Target, Spot> spot = t => t.Spot;
            list = Geometry.WithoutCoveringRows(list, spot, Item.Openable);
            list = Geometry.WithoutEchoes(list, spot);
            list = Geometry.WithoutGroupEchoes(list, spot);
            return Geometry.Unique(list, spot);
        }

        /// <summary>Reading order, then letters.</summary>
        private static List<Target> Finish(List<Target> list)
        {
            var ordered = Geometry.ReadingOrder(Geometry.Unique(list, t => t.Spot), t => t.Spot);
            var labels = Labels.Letters(ordered.Count);
            for (int i = 0; i < ordered.Count; i++) ordered[i].Label = labels[i];
            return ordered;
        }

        public List<Target> ScrollAreas()
        {
            Ready();
            var window = Native.GetForegroundWindow();
            var areas = new List<Target>();
            if (window == IntPtr.Zero) return areas;
            var bounds = Native.Bounds(window);
            foreach (var f in Query(window, _scrollable))
            {
                var frame = f.Target.Spot.Frame.Intersect(bounds);
                if (frame.Width <= 10 || frame.Height <= 10) continue;
                f.Target.Spot = new Spot(f.Target.Spot.Title, "ScrollArea", frame);
                areas.Add(f.Target);
            }
            areas = Geometry.ScrollAreas(areas, t => t.Spot.Frame);
            // Apps that report no scroll area: scroll the window itself.
            if (areas.Count == 0) areas.Add(new Target { Window = window, Spot = new Spot("window", "ScrollArea", bounds) });
            var digits = Labels.Digits(areas.Count);
            for (int i = 0; i < areas.Count; i++) areas[i].Label = digits[i];
            return areas;
        }

        /// <summary>A real click where the element is now. Its own Invoke action is the fallback when it is covered.</summary>
        public IList<int> Click(Target target, ClickKind kind, Func<IList<int>> held)
        {
            var frame = target.Spot.Frame;
            int x = (int)frame.MidX, y = (int)frame.MidY;
            try
            {
                if (target.Element != null)
                {
                    // The page may have moved since the scan.
                    var now = ToRect(target.Element.CurrentBoundingRectangle);
                    if (now.Width > 1 && now.Height > 1) { frame = now; x = (int)now.MidX; y = (int)now.MidY; }
                    tagPOINT point;
                    // A wrapped link's centre can be empty space: the app knows where it can be clicked.
                    if (target.Element.GetClickablePoint(out point) != 0 && frame.Contains(new Core.Point(point.x, point.y))) { x = point.x; y = point.y; }
                }
            }
            catch (COMException) { }
            catch (TimeoutException) { }
            var clickAt = new Rect(x, y, 0, 0);
            if (kind == ClickKind.Left && target.Element != null && !Uncovered(clickAt, target.Window) && Invoke(target.Element)) return new int[0];
            return Input.Click(x, y, kind, held);
        }

        private static bool Invoke(IUIAutomationElement element)
        {
            try
            {
                var pattern = element.GetCurrentPattern(10000) as IUIAutomationInvokePattern;
                if (pattern == null) return false;
                pattern.Invoke();
                return true;
            }
            catch (COMException) { return false; }
            catch (TimeoutException) { return true; }
        }
    }
}
