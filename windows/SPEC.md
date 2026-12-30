# HacKey for Windows: assumptions, expectations, design

The Mac app (`../Sources`) is the reference. This file records what was assumed, what
the Windows app is expected to do for every Mac feature, and how each point is checked.
"Unit" = `windows/tests` (runs anywhere). "E2E" = `windows/e2e` on a GitHub Windows runner.
"Hand" = needs a person at a real PC.

## 1. Assumptions

| # | Assumption | Why it matters |
|---|---|---|
| A1 | Windows 10 (1903+) or 11, x64 or ARM64 | .NET Framework 4.8 is preinstalled there: nothing to install |
| A2 | ⌘ becomes **Ctrl**, ⌥ becomes **Alt**, ⇧ stays **Shift**, ⌃ becomes **Win** | Keeps the same finger positions and the same meaning |
| A3 | No paid code signing | SmartScreen warns once on first run; updates are checked by SHA-256 |
| A4 | HacKey runs as a normal user by default | Windows stops a normal process from typing into administrator windows; a switch restarts HacKey as administrator |
| A5 | No permission prompt exists on Windows | The Mac "Allow Accessibility" flow becomes a one-time welcome note |
| A6 | Apps describe themselves through UI Automation | Same limit as Accessibility on the Mac: custom-drawn interfaces expose little |
| A7 | No telemetry, no network except "Check for Updates" | Same promise as the Mac app |
| A8 | Settings stay in one JSON file, `%APPDATA%\HacKey\settings.json` | Same key names as the Mac where the meaning is the same |

## 2. Expectations, feature by feature

### Click mode

| Mac | Windows | Checked by |
|---|---|---|
| ⇧⌘K (and ⌥⌘K until you set your own) toggles labels | Ctrl+Shift+K (and Ctrl+Alt+K) | Unit, E2E |
| Labels on the app window, menu bar, open menus, status icons, Dock | App window, its menus and pop-ups, taskbar, notification area, desktop icons when the desktop is in front | E2E |
| Letters `asdfjklgh…`, fixed width, reading order | Same | Unit |
| Fuzzy name search: exact, prefix, word, substring, initials, close letters | Same ranking | Unit |
| Typing a full label puts that element first | Same | Unit |
| Return clicks; ⇧Return right-clicks; ⌘Return command-clicks | Enter; Shift+Enter; Ctrl+Enter | Unit, E2E |
| Return on a Finder file name opens it | Enter on a File Explorer or desktop item double-clicks | Unit, E2E |
| Tab / ⇧Tab / Ctrl+Y move the highlight | Same | Unit, E2E |
| ⌥+letters pick a label directly | Alt+letters; the app's menu bar must not light up | Unit, E2E |
| Delete edits the search | Backspace | Unit |
| Esc leaves | Same | Unit, E2E |
| Mouse click, app switch, ⌘/⌃ shortcuts leave and still reach the app | Mouse click, app switch, Ctrl/Win shortcuts, Alt+Tab, Alt+F4 | Unit, E2E |
| Return with nothing typed does nothing | Same | Unit |
| Return pressed before the scan ends still clicks | Same | Unit |
| Shortcut modifiers still held for 0.9 s are ignored | Same | Unit |
| Open menus take over: only their items are labelled | Same, for classic, web and XAML menus | E2E (classic) |
| Text typed is shown in a pill at the bottom | Same | E2E screenshot |
| Highlighted element gets a green ring and green badge | Same | E2E screenshot |
| Page changes after the first look are relabelled (0.8, 1.5, 3 s) | Same | Hand |
| Nothing to label: beep, leave the mode | Same | Unit |
| Electron/Chromium apps get a longer first wait | Same | E2E (Edge) |

### Settings

| Mac | Windows | Checked by |
|---|---|---|
| Search by name (off: labels only, full label clicks at once) | Same | Unit, E2E |
| Press Return to click (off: clicks 0.4 s after typing stops) | Same | Unit, E2E |
| Continuous mode, leaves after clicking a text field | Same | Unit, E2E |
| Record a shortcut: modifiers + up to 3 keys, or a function key; clashes and system shortcuts refused with a reason | Same; the Windows system shortcuts are refused instead | Unit, E2E |
| Use Option key for HacKey (tap) | Use Alt key (tap). AltGr is not a tap | Unit, E2E |
| Scroll while typing: ⌥; and ⌥' or two held modifiers + letters; ⇧ ten times faster; speed | Alt+; and Alt+' or two held modifiers + letters | Unit, E2E |
| Arrow keys while typing: hold + IJKL/HJKL/WASD; ⇧ selects; ⌘ jumps | Hold Alt/Ctrl/Win; Shift selects; Ctrl jumps to line start/end (Home/End) | Unit, E2E |
| Scroll mode (hidden, `scrollModeEnabled`) with digits 0-9 | Same, Ctrl+Shift+J | Unit, E2E |
| Appearance System / Light / Dark | Same, follows the Windows app theme | E2E screenshot |
| Label size Small / Medium / Large | Same, scaled with display DPI | E2E screenshot |
| Caps Lock works as Option (hidutil) | Caps Lock works as Alt, inside HacKey's keyboard hook: nothing to undo after quitting | E2E |
| Open at login | `HKCU\…\Run`, or a scheduled task when running as administrator | E2E |
| Turn off in the app you were just using | Same, by program name | Unit, E2E |
| Restore defaults (keeps the ignored apps) | Same | E2E |
| Check for Updates | Same, from releases tagged `win-v*`; the Mac release feed is left alone | Unit, E2E (local feed, test build) |
| Single instance | Same; a second start opens the panel | E2E |
| Tray icon: click for panel, right-click for menu | Same, notification area | Hand |

### Safety rules

| Rule | Checked by |
|---|---|
| Never activate inside HacKey's own panel | Unit, E2E |
| Key-up of a swallowed key is swallowed too | Unit |
| HacKey's own injected input is ignored by its hook | Unit, E2E |
| No modifier is left stuck after HacKey injects input | Unit, E2E |
| Never draw a label on something hidden behind another program's window (hiding by a control in the same window is not detected) | E2E |
| Hooks are reinstalled after unlock and resume, and as soon as Windows is seen to have dropped them | Hand |
| A hung app must not freeze the keyboard: all UI Automation calls run off the hook thread with timeouts | Design |

## 3. What we build

```
windows/
  Core/     Pure C#: session state machine, key router, settings, fuzzy, labels, geometry
  App/      Keyboard and mouse hooks, UI Automation scanner, input, overlay, panel, tray, updater
  tests/    Unit tests for Core (the Mac tests, ported, plus Windows-only rules)
  e2e/      A fixture window and a driver that runs the real HacKey.exe
```

* **One exe**, `HacKey.exe`, built for any CPU. No runtime or DLL to install.
* **Hooks** (`WH_KEYBOARD_LL`, `WH_MOUSE_LL`) replace the event tap.
* **UI Automation** replaces the Accessibility tree; one cached query per window.
* **Layered click-through top-most windows**, one per display, replace the overlay panel.
* **`SendInput`** replaces `CGEvent`. Clicks are real clicks, as on the Mac. Keys and wheel
  turns are injected after the keyboard hook has returned, never from inside it.
* A consumed key with a modifier held is followed by an unused key code, so Windows does
  not open a menu bar or the Start menu when the modifier is released.

## 4. Where Windows differs and cannot be made identical

| Point | Reason | What HacKey does |
|---|---|---|
| Administrator windows | Windows blocks input from normal processes | "Run as administrator" switch |
| UAC prompt and lock screen | Secure desktop, closed to every tool | Nothing to do |
| Start menu and notification flyouts may be drawn above the labels | Only signed, installed "UIAccess" programs may draw above them | Needs paid or locally trusted signing; not done |
| Exclusive full-screen games | No window can draw over them | Borderless full screen works |
| Ctrl+Alt is also AltGr on some layouts | Windows treats them alike | Change the second shortcut in the panel |

After a scroll while typing, Windows keeps seeing the held modifiers as up until you press another key
or let go. A mouse Ctrl-click made while still holding Ctrl straight after a Ctrl+Alt scroll is a plain click.

## 5. What the runners cover, and what they cannot

Covered on GitHub runners (screenshots in [docs/windows](../docs/windows/README.md)):

* The Mac stress run: full screen, a second display (virtual), a menu taller than its window,
  150 rapid toggles with a leak check, multi-key shortcut recording. Plus 300 controls and 40
  clicks in a row.
* 1920x1080, and 125% and 150% scaling, changed while running and at start.
* German, French and Russian keyboard layouts, and AltGr on German.
* Notepad, Notepad++, Visual Studio Code, Edge, File Explorer, the desktop.
* The tray icon, its menu and Quit. Updating, and refusing a bad download.
* Settings combinations, light and dark at three label sizes, high contrast, the Windows Settings
  app, install and uninstall, and random settings and key streams against the rules.
* Windows Server 2025, Server 2022 and Windows 11 on ARM.
* Every setting changed in the panel and then tried. System tools: Task Manager, Control Panel, Services,
  Registry Editor, a console window, Paint, the Run dialog.
* First install on a clean runner from the built download: SmartScreen ("Windows protected your PC",
  More info, Run anyway), HacKey's install question, first run, uninstall. Also a quiet install by a
  standard user.

Not covered, needs a person at a real PC:

* A physical keyboard and mouse.
* Lock and unlock, sleep and resume (locking a runner ends its desktop session).
* A normal (non-administrator) HacKey facing administrator windows: runners run everything elevated.
* The UAC prompt, Start menu and notification flyouts, the welcome balloon. SmartScreen was switched on by
  policy on the runner; a home PC shows the same window.
* Two monitors with different scaling. Microsoft Office, Teams and your own daily apps.

The ARM runner opens its own WSL install window on a timer. A check it demonstrably interrupted
is repeated once and marked RETRY in the log.

An Explorer restart is tested on x64 only: the ARM runner's desktop does not come back usable after it.
