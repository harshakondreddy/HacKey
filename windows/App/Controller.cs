using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using HacKey.Core;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace HacKey
{
    /// <summary>
    /// Connects the router and session (decisions) to hooks, scanner, overlay and input (effects).
    /// It lives on a thread of its own: Windows lets keys past a hook whose thread is busy, so the panel,
    /// menus and message boxes must never share it. The public members may be called from the UI thread.
    /// </summary>
    internal sealed class Controller : IDisposable
    {
        private readonly string _settingsPath;
        private readonly Session _session;
        private readonly Router _router;
        private readonly Scanner _scanner = new Scanner();
        private readonly Overlay _overlay = new Overlay();
        /// <summary>_ui posts to the hooks' thread; _app to the thread that shows the panel.</summary>
        private Control _ui;
        private bool _disposed;
        private readonly Control _app = new Control();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly int _own = Process.GetCurrentProcess().Id;

        private List<Target> _targets = new List<Target>();
        private int _generation;
        private bool _expectMenu;
        private int _modeProcess;
        private volatile int[] _heldModifiers = new int[0];

        private IntPtr _keyboardHook, _mouseHook, _winEventHook;
        private Native.HookProc _keyboardProc, _mouseProc;
        private Native.WinEventProc _winEventProc;
        private readonly Timer _rehook = new Timer { Interval = 60000 };
        private readonly Timer _deaf = new Timer { Interval = 500 };
        private int _heard = Environment.TickCount, _reinstalled = Environment.TickCount;

        public event Action SettingsChanged;
        /// <summary>The last app in front that is not HacKey or the taskbar: for "Turn off in ...".</summary>
        public string LastApp { get; private set; }

        public Controller(string settingsPath)
        {
            _settingsPath = settingsPath;
            _session = new Session(SettingsFile.Load(settingsPath));
            Normalize(_session.Settings);
            _router = new Router(_session)
            {
                CharOf = CharOf,
                CanActivate = CanActivate,
                AppIgnored = () => Ignored(Native.ProgramOf(Native.GetForegroundWindow())),
                StillDown = vk => Input.IsLifted(vk) || (Native.GetAsyncKeyState(vk) & 0x8000) != 0,
            };
            var handle = _app.Handle; // BeginInvoke needs it
            var ready = new ManualResetEvent(false);
            var thread = new Thread(() =>
            {
                _ui = new Control();
                var own = _ui.Handle;
                Application.ThreadException += (s, e) => Log.Line("error: " + e.Exception);
                ready.Set();
                Application.Run();
            }) { IsBackground = true, Name = "hooks", Priority = ThreadPriority.Highest };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.WaitOne();
        }

        /// <summary>Runs on the hooks' thread and waits: that thread never waits for the caller's in turn.</summary>
        private void OnHookThread(Action action)
        {
            // The panel can still report losing focus while HacKey is quitting.
            if (_disposed) return;
            if (_ui.InvokeRequired) _ui.Invoke(action);
            else action();
        }

        private void Changed()
        {
            if (SettingsChanged != null) _app.BeginInvoke(SettingsChanged);
        }

        public void Record(ShortcutSlot? slot) { OnHookThread(() => _router.StartRecording(slot)); }

        public Settings Settings { get { return _session.Settings; } }
        public Router Router { get { return _router; } }

        public void Start()
        {
            bool capitals = CapitalsAreOn();
            OnHookThread(() => StartHere(capitals));
        }

        private void StartHere(bool capitals)
        {
            InstallHooks();
            _winEventProc = (hook, evt, window, idObject, idChild, thread, time) => Guard(() => ForegroundChanged(window));
            _winEventHook = Native.SetWinEventHook(3, 3, IntPtr.Zero, _winEventProc, 0, 0, 0);
            ForegroundChanged(Native.GetForegroundWindow());
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            // Windows silently drops a hook that once answered too slowly; put them back now and then.
            // Never while keys are arriving: one on its way to the old hooks would slip past both.
            // A mouse jiggler or a remote tool may never leave it quiet: after five skips, do it anyway.
            int skipped = 0;
            _rehook.Tick += (s, e) =>
            {
                if (_session.Mode != Mode.Idle || _router.Modifiers != Mods.None) return;
                if (!QuietFor(2000) && ++skipped < 5) return;
                skipped = 0;
                InstallHooks();
            };
            _rehook.Start();
            _deaf.Tick += (s, e) => CheckHooksHear();
            _deaf.Start();
            _scanner.WarmUp();
            Warmup.Compile();
            if (capitals && (Settings.CapsLockAsOption || Settings.CapsLockTogglesArrows)) CapitalsOff();
            if (Log.Path != null) WatchForStalls();
        }

        /// <summary>With --log only: note when the hook's thread stops answering.</summary>
        private void WatchForStalls()
        {
            new Thread(() =>
            {
                var answered = new AutoResetEvent(false);
                while (true)
                {
                    var watch = Stopwatch.StartNew();
                    // Gone once HacKey is quitting.
                    try { _ui.BeginInvoke((Action)(() => answered.Set())); }
                    catch (InvalidOperationException) { return; }
                    // Say so while it is still stuck, or a hang that never ends leaves no trace.
                    while (!answered.WaitOne(2000)) Log.Line("stalling " + watch.ElapsedMilliseconds + "ms");
                    if (watch.ElapsedMilliseconds > 500) Log.Line("stalled " + watch.ElapsedMilliseconds + "ms");
                    Thread.Sleep(200);
                }
            }) { IsBackground = true }.Start();
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) { Guard(Recover); }
        private void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            // Also raised for the charger and the battery level: nothing was missed then.
            if (e.Mode != PowerModes.StatusChange) Guard(Recover);
        }
        private void OnDisplayChanged(object sender, EventArgs e) { Guard(() => Cancel()); }

        /// <summary>Lock screen or sleep: releases were missed and labels are stale.</summary>
        private void Recover()
        {
            Cancel();
            // Caps Lock acting as Alt pressed Alt itself: nobody else will let it go.
            if (_router.CapsHeld) Input.Queue(() => Input.Modifier(Vk.LAlt, false));
            _router.Reset();
            Input.Forget();
            _sending.Clear();
            _heldModifiers = new int[0];
            InstallHooks();
        }

        /// <summary>
        /// Windows says there was input that neither hook was told about: they have been dropped. Put them back
        /// at once instead of staying dead until the next routine reinstall.
        /// </summary>
        private void CheckHooksHear()
        {
            var last = new Native.LASTINPUTINFO { cbSize = Marshal.SizeOf(typeof(Native.LASTINPUTINFO)) };
            if (!Native.GetLastInputInfo(ref last) || unchecked(last.dwTime - _heard) < 1000) { _unheard = null; return; }
            // The first key after a pause looks the same until its hook has run. Deaf only if it is still unheard
            // on the next look: reinstalling right away would let that very key slip through to the app.
            if (_unheard != _heard) { _unheard = _heard; return; }
            if (unchecked(Environment.TickCount - _reinstalled) < 5000) return;
            Log.Line("hooks heard nothing of the latest input: reinstalling");
            _reinstalled = Environment.TickCount;
            InstallHooks();
        }

        private int? _unheard;

        private static bool QuietFor(int milliseconds)
        {
            var last = new Native.LASTINPUTINFO { cbSize = Marshal.SizeOf(typeof(Native.LASTINPUTINFO)) };
            return Native.GetLastInputInfo(ref last) && unchecked(Environment.TickCount - (int)last.dwTime) >= milliseconds;
        }

        private void InstallHooks()
        {
            var module = Native.GetModuleHandle(null);
            if (_keyboardProc == null) { _keyboardProc = Keyboard; _mouseProc = Mouse; }
            var keyboard = Native.SetWindowsHookEx(13, _keyboardProc, module, 0);
            var mouse = Native.SetWindowsHookEx(14, _mouseProc, module, 0);
            if (_keyboardHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_keyboardHook);
            if (_mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_mouseHook);
            _keyboardHook = keyboard;
            _mouseHook = mouse;
            if (keyboard == IntPtr.Zero) Log.Line("keyboard hook failed " + Marshal.GetLastWin32Error());
            else Log.Line("ready");
        }

        private static void Guard(Action action)
        {
            try { action(); }
            catch (Exception error) { Log.Line("error: " + error); }
        }

        private IntPtr Keyboard(int code, IntPtr wParam, IntPtr lParam)
        {
            _heard = Environment.TickCount;
            if (code >= 0)
            {
                try
                {
                    var key = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    // HacKey's own injected keys pass straight through.
                    if (key.extraInfo != Input.Marker)
                    {
                        int message = wParam.ToInt32();
                        bool down = message == 0x100 || message == 0x104;
                        // Windows gives up on a slow hook and lets the key through: leave a trace if it gets close.
                        int waited = unchecked(Environment.TickCount - key.time);
                        var watch = Stopwatch.StartNew();
                        _rawExtended = (key.flags & 1) != 0;
                        var swallow = Handle(Translate(key.vkCode, key.scanCode, down), key.scanCode, down);
                        if (waited > 100 || watch.ElapsedMilliseconds > 100) Log.Line("slow key " + key.vkCode + ": waited " + waited + "ms, took " + watch.ElapsedMilliseconds + "ms");
                        // It may have been dropped for that, without a word: put the hooks in again.
                        if (watch.ElapsedMilliseconds > 250) _ui.BeginInvoke((Action)(() => Guard(InstallHooks)));
                        if (swallow) return new IntPtr(1);
                    }
                }
                catch (Exception error) { Log.Line("keyboard: " + error); }
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private bool _semicolonDown;

        /// <summary>The key as Windows reported it, and what it is matched as.</summary>
        private int _rawKey, _matchedKey;
        private bool _rawExtended;

        /// <summary>Keys whose press HacKey is sending on itself, so their release has to follow it.</summary>
        private readonly HashSet<int> _sending = new HashSet<int>();

        private int Translate(int vk, int scan, bool down)
        {
            // Decided on the press and kept until the release, whatever the modifiers do in between.
            if (vk == 'M' && scan == 0x27)
            {
                if (down && !_semicolonDown)
                    _semicolonDown = _session.Mode == Mode.Idle && Settings.TypingScrollEnabled
                        && Vk.IsPhysicalSemicolon(vk, scan, _router.Modifiers, Settings.TypingScrollUp, Settings.TypingScrollDown);
                bool semicolon = _semicolonDown;
                if (!down) _semicolonDown = false;
                _rawKey = vk;
                return _matchedKey = semicolon ? Vk.Semicolon : vk;
            }
            _rawKey = vk;
            return _matchedKey = Vk.Physical(vk, scan);
        }

        private bool Handle(int vk, int scan, bool down)
        {
            var before = _session.Mode;
            var outcome = _router.Key(vk, scan, down, _clock.Elapsed.TotalSeconds);
            _heldModifiers = _router.HeldModifierKeys.ToArray();
            var held = _heldModifiers;
            if (Log.Path != null && Vk.ModifierOf(vk) != Mods.None) Log.Line("modifier " + vk + (down ? " down" : " up"));
            var alt = outcome.InjectAlt;
            var release = outcome.ReleaseModifier;
            var send = outcome.Send;
            var mask = outcome.Mask;
            if (alt != null || release != null || send != null || mask)
                Input.Queue(() =>
                {
                    if (alt != null) Input.Modifier(Vk.LAlt, alt.Value);
                    if (mask) Input.Mask();
                    if (release != null) Input.Modifier(release.Value, false);
                    if (send != null) Settle(Input.PressKey(send, held));
                });
            bool swallow = outcome.Swallow;
            if (Vk.ModifierOf(vk) != Mods.None) Input.Heard(vk);
            else if (alt != null) Input.Heard(Vk.LAlt);
            // A key of the person's own while a modifier they hold is still up after a scroll: put it back first.
            // Not VK_PACKET, text typed by another program: it carries its character, not a key.
            else if (down && !swallow && send == null && Input.AnyLifted && _rawKey != 0xE7)
            {
                int raw = _rawKey;
                bool extended = _rawExtended;
                _sending.Add(raw);
                Input.Queue(() => Input.PressAgain(raw, scan, extended, held));
                swallow = true;
            }
            // Or the release would overtake the press still waiting to be sent, and the key would stay down.
            else if (!down && _sending.Remove(_rawKey))
            {
                int raw = _rawKey;
                bool extended = _rawExtended;
                Input.Queue(() => Input.Release(raw, scan, extended));
                swallow = true;
            }
            if (down && (before != Mode.Idle || outcome.Swallow))
                Log.Line("key " + vk + " swallowed " + outcome.Swallow + ", mode " + _session.Mode + ", query '" + _session.Query + "', visible " + _session.Visible.Count);
            Apply(outcome.Effects);
            if (outcome.NewSettings != null) Update(outcome.NewSettings);
            if (outcome.Notice != null) Notify(outcome.Notice);
            if (outcome.RecordingChanged) Changed();
            return swallow;
        }

        private IntPtr Mouse(int code, IntPtr wParam, IntPtr lParam)
        {
            _heard = Environment.TickCount;
            int message = wParam.ToInt32();
            // Moves are ignored: this hook runs for every one of them.
            if (code >= 0 && message != 0x200)
            {
                try
                {
                    var mouse = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    if (mouse.extraInfo != Input.Marker)
                    {
                        _router.PointerUsed();
                        bool button = message == 0x201 || message == 0x204 || message == 0x207 || message == 0x20B;
                        // A click of the user's own ends the mode.
                        if (button && _session.Mode != Mode.Idle)
                        {
                            Log.Line("left: mouse button");
                            Cancel();
                        }
                    }
                }
                catch (Exception error) { Log.Line("mouse: " + error); }
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private void ForegroundChanged(IntPtr window)
        {
            if (window == IntPtr.Zero) return;
            // A release can be missed from here on (an administrator window): stop vouching for lifted keys.
            Input.Forget();
            int process = Native.ProcessOf(window);
            if (process != _own && !Scanner.IsShell(window))
            {
                var name = Native.ProgramOf(window);
                if (name.Length > 0) LastApp = name;
            }
            if (_session.Mode == Mode.Idle || process == _modeProcess) return;
            // These notices arrive late: one about a window that is no longer in front, while the app being
            // labelled still is, must not take the labels down.
            if (Native.ProcessOf(Native.GetForegroundWindow()) == _modeProcess) return;
            _modeProcess = process;
            // Not into HacKey itself or an app it is turned off in.
            if (!CanActivate())
            {
                Log.Line("left: " + Native.ProgramOf(window) + " came to the front");
                Cancel();
            }
            else
            {
                Log.Line("followed " + Native.ProgramOf(window) + " to the front, was in " + _session.Mode);
                Apply(_session.Follow());
            }
        }

        private bool Ignored(string program) { return Settings.IgnoredApps.Contains(program); }

        private bool CanActivate()
        {
            var window = Native.GetForegroundWindow();
            // Our own panel would scan itself and swallow what is typed into it. A hidden window of ours
            // can be left in front after it closes: that is not being "inside HacKey".
            if (window != IntPtr.Zero && Native.ProcessOf(window) == _own && Native.IsWindowVisible(window)) return false;
            return !Ignored(Native.ProgramOf(window));
        }

        /// <summary>
        /// The held modifiers, asked on the thread that hears the keyboard: a release still waiting to be heard
        /// there comes first. Read from outside, a key just let go looks held and gets pressed again.
        /// </summary>
        private IList<int> HeldNow() { return (IList<int>)_ui.Invoke((Func<IList<int>>)(() => _heldModifiers)); }

        private string CharOf(int vk)
        {
            var window = Native.GetForegroundWindow();
            int unused;
            var layout = Native.GetKeyboardLayout(window == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(window, out unused));
            // Never ToUnicode here: it would eat the dead keys the user is typing.
            var typed = vk == _matchedKey ? _rawKey : vk;
            var c = Native.MapVirtualKeyEx((uint)typed, 2, layout) & 0xFFFF;
            if (vk >= Vk.NumPad0 && vk <= Vk.NumPad0 + 9) return (vk - Vk.NumPad0).ToString();
            return c > 32 ? ((char)c).ToString() : c == 32 ? " " : Router.DefaultChar(vk);
        }

        /// <returns>What to tell the user, when a shortcut of theirs had to change.</returns>
        private static string Normalize(Settings settings)
        {
            var defaults = new Settings();
            string told = null;
            // A shortcut on keys that now scroll would never be seen again.
            if (settings.TypingScrollTakes(settings.ClickPrimary))
            {
                settings.ClickPrimary = settings.ClickSecondary = defaults.ClickPrimary;
                if (settings.TypingScrollTakes(settings.ClickPrimary))
                {
                    settings.TypingScrollUp = defaults.TypingScrollUp;
                    settings.TypingScrollDown = defaults.TypingScrollDown;
                }
                told = "Scrolling uses those keys: Click is " + settings.ClickPrimary.Display + " again";
            }
            if (settings.TypingScrollTakes(settings.Scroll)) settings.Scroll = defaults.Scroll;
            // Scroll-while-typing was asked for explicitly, so the hidden second Click shortcut gives way.
            if (settings.TypingScrollTakes(settings.ClickSecondary)) settings.ClickSecondary = settings.ClickPrimary;
            return told;
        }

        public void Update(Settings settings)
        {
            // Read on the caller's thread: the hooks' thread has no keyboard focus to keep this up to date.
            bool capitals = CapitalsAreOn();
            OnHookThread(() => UpdateHere(settings, capitals));
        }

        private void UpdateHere(Settings settings, bool capitals)
        {
            var told = Normalize(settings);
            // A change made with the mouse may take away the row that was waiting for keys.
            _router.StartRecording(null);
            Cancel();
            var before = _session.Settings;
            // Once Caps Lock is given another job there is no key left to switch capitals off with.
            if (capitals && (settings.CapsLockAsOption && !before.CapsLockAsOption || settings.CapsLockTogglesArrows && !before.CapsLockTogglesArrows))
                CapitalsOff();
            _session.Settings = settings;
            if (!SettingsFile.Save(settings, _settingsPath))
            {
                Log.Line("could not save settings");
                // Never let a change quietly be gone at the next start.
                told = told ?? "HacKey could not save this setting: it will be lost when HacKey quits";
            }
            Changed();
            if (told != null) Notify(told);
        }

        private static bool CapitalsAreOn() { return (Native.GetKeyState(Vk.CapsLock) & 1) != 0; }

        private static void CapitalsOff()
        {
            Input.Queue(() => { Input.Modifier(Vk.CapsLock, true); Input.Modifier(Vk.CapsLock, false); });
        }

        private void Notify(string text)
        {
            var settings = Settings;
            bool dark = settings.Appearance == AppearanceMode.Dark || settings.Appearance == AppearanceMode.System && Windows10.DarkTheme;
            _overlay.Show(new Badge[0], text, dark, 14);
            int shown = _generation;
            // Unless labels have come up since.
            Later(1200, () => { if (shown == _generation && _session.Mode == Mode.Idle) _overlay.Hide(); });
        }

        public void Change(Action<Settings> edit)
        {
            bool capitals = CapitalsAreOn();
            OnHookThread(() =>
            {
                var settings = Settings.Clone();
                edit(settings);
                UpdateHere(settings, capitals);
            });
        }

        /// <summary>
        /// The user may let go of a modifier while input is being injected, and the injection then presses it
        /// again. Once the hook has seen everything, release what is no longer really held, or it stays stuck.
        /// </summary>
        private void Settle(IList<int> pressedAgain)
        {
            if (pressedAgain.Count == 0) return;
            _ui.BeginInvoke((Action)(() =>
            {
                foreach (var vk in pressedAgain.Where(vk => !_heldModifiers.Contains(vk)))
                {
                    int stale = vk;
                    Input.Queue(() => Input.Modifier(stale, false));
                }
            }));
        }

        public void Cancel([System.Runtime.CompilerServices.CallerMemberName] string why = null)
        {
            if (_session.Mode != Mode.Idle && Log.Path != null)
                Log.Line(why + " ended " + _session.Mode + " mode, in front " + Native.ClassOf(Native.GetForegroundWindow()));
            Apply(_session.Deactivate());
        }

        private void Later(int milliseconds, Action action)
        {
            var timer = new Timer { Interval = milliseconds };
            timer.Tick += (s, e) => { timer.Dispose(); Guard(action); };
            timer.Start();
        }

        /// <summary>Called from inside the hook: everything slow is queued.</summary>
        private void Apply(IEnumerable<Effect> effects)
        {
            foreach (var effect in effects)
            {
                switch (effect.Kind)
                {
                    case EffectKind.Scan:
                        _expectMenu = false;
                        _modeProcess = Native.ProcessOf(Native.GetForegroundWindow());
                        StartScan(effect.Mode, ++_generation);
                        break;
                    case EffectKind.Rescan:
                        int again = ++_generation;
                        var mode = effect.Mode;
                        // Give the clicked app a moment to react before looking at it again.
                        Later(300, () => StartScan(mode, again));
                        break;
                    case EffectKind.Render:
                        _ui.BeginInvoke((Action)Render);
                        break;
                    case EffectKind.Hide:
                        _scanner.Wanted = ++_generation;
                        _targets = new List<Target>();
                        _overlay.Hide();
                        break;
                    case EffectKind.Click:
                        if (effect.Index < 0 || effect.Index >= _targets.Count) break;
                        var target = _targets[effect.Index];
                        var kind = effect.Click;
                        _expectMenu = kind == ClickKind.Right;
                        Log.Line("click " + kind + " label '" + target.Label + "' " + target.Spot.Role + " '" + target.Spot.Title + "' at " + target.Spot.Frame);
                        _scanner.Post(() => Settle(_scanner.Click(target, kind, HeldNow)));
                        break;
                    case EffectKind.FocusScrollArea:
                        if (effect.Index < 0 || effect.Index >= _targets.Count) break;
                        // The wheel goes to whatever is under the pointer.
                        var area = _targets[effect.Index].Spot.Frame;
                        Input.Queue(() => Input.MoveMouse((int)area.MidX, (int)area.MidY));
                        break;
                    case EffectKind.Scroll:
                        int dx = effect.Dx, dy = effect.Dy;
                        Input.Queue(() => Input.Scroll(dx, dy, HeldNow));
                        break;
                    case EffectKind.AutoClick:
                        int version = effect.Index;
                        Later(400, () => Apply(_session.AutoClick(version)));
                        break;
                }
            }
        }

        private void StartScan(Mode mode, int generation)
        {
            if (generation != _generation || _session.Mode != mode) return;
            _scanner.Wanted = generation;
            bool waitForMenu = _expectMenu && mode == Mode.Click;
            _expectMenu = false;
            int maxTargets = Settings.MaxTargets;
            var watch = Stopwatch.StartNew();
            _scanner.Post(() =>
            {
                if (_scanner.Wanted != generation) return;
                var found = Look(mode, generation, maxTargets, waitForMenu);
                _ui.BeginInvoke((Action)(() => Guard(() =>
                {
                    // Superseded by a newer scan, or the mode ended while scanning.
                    if (generation != _generation || _session.Mode != mode)
                    {
                        Log.Line(mode + " scan dropped: " + (generation != _generation ? "a newer one started" : "the mode is now " + _session.Mode));
                        return;
                    }
                    Log.Line(mode + " scan took " + watch.ElapsedMilliseconds + "ms, found " + found.Count + " targets");
                    _targets = found;
                    LogTargets();
                    // Nothing to label: say so, rather than ending without a sign.
                    if (found.Count == 0) SystemSounds.Beep.Play();
                    Load(found);
                    // Not after a right-click: a later look would label the page instead of the menu.
                    if (mode == Mode.Click && !waitForMenu) RefreshLater(generation, new[] { 800, 1500, 3000 });
                })));
            });
        }

        private List<Target> Look(Mode mode, int generation, int maxTargets, bool waitForMenu)
        {
            if (mode == Mode.Scroll) return _scanner.ScrollAreas();
            int windows;
            var targets = _scanner.Scan(maxTargets, waitForMenu, out windows);
            var type = Native.ClassOf(Native.GetForegroundWindow());
            // A Chromium, Electron or Firefox app builds its tree only once asked, which can take seconds.
            if (type.StartsWith("Chrome_WidgetWin") || type == "MozillaWindowClass")
            {
                int before = targets.Count(t => t.Spot.Role != "TaskbarItem");
                for (int i = 0; i < 4 && before < 40 && targets.Count(t => t.Spot.Role != "TaskbarItem") < before + 5 && _scanner.Wanted == generation; i++)
                {
                    Thread.Sleep(450);
                    targets = _scanner.Scan(maxTargets, waitForMenu, out windows);
                }
            }
            // After an app switch or a page load there may be nothing yet: wait a little before giving up.
            foreach (var pause in new[] { 400, 800 })
            {
                if (targets.Any(t => t.Spot.Role != "TaskbarItem") || _scanner.Wanted != generation) break;
                // Only the taskbar: an app read for the first time can come back empty once. One more look.
                if (targets.Count > 0 && pause != 400) break;
                Thread.Sleep(pause);
                targets = _scanner.Scan(maxTargets, waitForMenu, out windows);
            }
            // Web apps open their context menu a beat after the click.
            for (int i = 0; waitForMenu && i < 3 && !targets.Any(t => t.Spot.Role == "MenuItem"); i++)
            {
                Thread.Sleep(250);
                targets = _scanner.Scan(maxTargets, true, out windows);
            }
            return targets;
        }

        private void LogTargets()
        {
            if (Log.Path == null) return;
            foreach (var t in _targets) Log.Line("target\t" + t.Label + "\t" + t.Spot.Role + "\t" + t.Spot.Title.Replace('\n', ' ').Replace('\t', ' ') + "\t" + t.Spot.Frame);
        }

        private void Load(List<Target> found)
        {
            Apply(_session.Load(found.Select(t => new Item(t.Spot.Title, t.Spot.Role, t.Label))));
        }

        /// <summary>Pages keep loading after the first look: look again a few times and relabel if something changed.</summary>
        private void RefreshLater(int generation, int[] delays)
        {
            if (delays.Length == 0) return;
            Later(delays[0], () =>
            {
                if (generation != _generation || !_session.CanRefresh) return;
                int maxTargets = Settings.MaxTargets;
                _scanner.Post(() =>
                {
                    if (_scanner.Wanted != generation) return;
                    int windows;
                    var found = _scanner.Scan(maxTargets, false, out windows);
                    _ui.BeginInvoke((Action)(() => Guard(() =>
                    {
                        if (generation != _generation || !_session.CanRefresh) return;
                        if (found.Count > 0 && !found.Select(t => t.Key).SequenceEqual(_targets.Select(t => t.Key)))
                        {
                            Log.Line("page changed: " + _targets.Count + " -> " + found.Count + " targets");
                            _targets = found;
                            LogTargets();
                            Load(found);
                        }
                        RefreshLater(generation, delays.Skip(1).ToArray());
                    })));
                });
            });
        }

        private bool DarkTheme
        {
            get { return Settings.Appearance == AppearanceMode.Dark || Settings.Appearance == AppearanceMode.System && Windows10.DarkTheme; }
        }

        private void Render()
        {
            if (_session.Mode == Mode.Idle) { _overlay.Hide(); return; }
            var focused = _session.FocusedIndex;
            var badges = _session.Visible.Where(i => i < _targets.Count)
                .Select(i => new Badge { Label = _targets[i].Label, Role = _targets[i].Spot.Role, Frame = _targets[i].Spot.Frame, Focused = i == focused })
                .ToList();
            _overlay.Show(badges, _session.Query, DarkTheme, Settings.LabelSize.FontSize());
        }

        public void Dispose()
        {
            OnHookThread(DisposeHere);
            _disposed = true;
        }

        private void DisposeHere()
        {
            _rehook.Stop();
            _deaf.Stop();
            if (_keyboardHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_keyboardHook);
            if (_mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_mouseHook);
            if (_winEventHook != IntPtr.Zero) Native.UnhookWinEvent(_winEventHook);
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            Application.ExitThread();
        }
    }
}
