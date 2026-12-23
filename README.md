# HacKey

HacKey is a local-first macOS keyboard navigation tool inspired by Vimium and Homerow. It scans the frontmost window's Accessibility tree, displays keyboard labels over actionable elements, and lets you click or scroll without reaching for the mouse.

> **Status: In development.** Features and setup instructions may change. Accessibility coverage varies by application.

## Requirements

- macOS 13 (Ventura) or later.
- Xcode Command Line Tools for building and testing with Swift.
- Accessibility permission for the built `Hackey` executable.

## Install as an app

Run `scripts/build-app.sh`, then drag `build/HacKey.app` to Applications. It lives in the menu bar (keyboard icon) and asks only for **Accessibility**. Click the icon to open the settings panel (there is no separate Settings window; right-click the icon to quit). It has real switches and pop-up menus, grouped as Shortcuts (click to record a new one, ↺ to reset), Click mode (search by name, press Return to click, continuous mode), Scroll mode (scroll keys, speed), Arrow keys while typing, and General (open at login, turn off in the current app). The footer shows whether Accessibility, the only permission HacKey needs, is granted, and flags Screen Recording or Input Monitoring if they are on but unneeded. `scripts/build-app.sh` signs with a certificate named "HacKey Local Signing" if you have one (so the Accessibility grant survives rebuilds), otherwise ad-hoc. Ad-hoc signed builds lose the Accessibility grant on rebuild; set `HACKEY_SIGN_IDENTITY` to a code-signing certificate to keep it.

## Build and Run

1. Download or clone this repository.
2. Open a terminal in the repository folder containing `Package.swift`.
3. Run `swift build`.
4. Start HacKey with `swift run` or `./.build/debug/Hackey`.

The debug executable is produced at `.build/debug/Hackey`. The executable name is `Hackey`, even though the repository is named `HacKey`.

For development, keep the terminal session open while the app runs. Console diagnostics are available there. A **Hackey** item appears in the macOS menu bar.

### First Launch: Accessibility Permission

Grant access in **System Settings → Privacy & Security**:

- **macOS 27.3 or later:** **System & App Protection Override**. The Accessibility page there only lists assistive tools. If you choose individual apps, HacKey activates only over those.
- **Earlier versions:** **Accessibility** (**Device Control and Data Access** on 27.0 to 27.2).

HacKey requires this permission to inspect application interfaces and perform interactions. If permission appears enabled but interactions do not work, quit HacKey, check that the entry corresponds to the executable you are running, and relaunch. You may need to remove and re-add the entry.

### Restarting After Changes

Quit the existing instance through **Hackey → Quit Hackey** before rebuilding and relaunching. Avoid running multiple instances: they can compete for global shortcuts and event handling.

Run `swift build` after changes, then start the executable again.

## Tests

| Command | What it checks | Needs |
|---|---|---|
| `swift test` | Keyboard behaviour, settings, labels, geometry (`HackeyCore`) | macOS or Linux |
| `scripts/e2e.sh` | The real app against a fixture window | macOS desktop, Accessibility permission for both built binaries |
| `scripts/e2e-app.sh` | The same test, packaged as an app | The same permission, for `.build/HackeyE2E.app` only, not your terminal |

CI runs both on every pull request. See [docs/TEST_PLAN.md](docs/TEST_PLAN.md) and [docs/BUGS.md](docs/BUGS.md).

## Default Global Shortcuts

| Action | Shortcut |
|---|---|
| Toggle Click mode | `Cmd+Shift+K` |
| Toggle Click mode, secondary shortcut | `Cmd+Option+K` |
| Toggle Scroll mode | `Cmd+Shift+J` |

These shortcuts use two modifiers to reduce conflicts with ordinary typing. They can still conflict with shortcuts configured in other applications.

## Click Mode

Activate Click mode over an application window. HacKey displays short labels over the actionable elements it finds.

- **Search:** Type letters, numbers, spaces, or `_ - . /` to search visible target text. Matching is case-insensitive and fuzzy, ranked by exact match, prefix, word start, substring, initials, then close letters. Press `Return` to click the focused result; a `Return` pressed before the scan finishes is remembered.
- **Badge letters:** typing a badge's letters (for a `dt` badge, type `d`, `t`) selects that element first; press `Return` to click it. Holding `Option` while typing clicks as soon as the label is complete.
- **Fuzzy names:** `dwnl` finds `Downloads`, `ss` finds `System Settings`. Turn **Search by name** off in Settings for keystroke-only use: only badge letters are read and a complete label clicks at once.
- **Continuous mode:** with **Continuous mode** on, Click mode re-scans after each click and continues until `Escape`.
- **Whole screen:** besides the frontmost window, the app's menu bar, every app's menu-bar icons and (if not auto-hidden) the Dock get badges.
- **Cycle targets:** Use `Tab` to move forward or `Ctrl+Y` to move backward.
- **Left-click:** `Return`.
- **Right-click:** `Shift+Return`.
- **Command-click:** `Cmd+Return`, for example to open a supported link in a new tab.
- **Edit search:** `Delete` or `Backspace` removes the last character.
- **Exit:** `Escape` leaves Click mode without clicking. Other `Cmd` or `Control` shortcuts, a mouse click, or switching apps also exit, and the shortcut reaches the app.

## Arrow keys while typing

Panel → **Arrow keys while typing** (off by default). Hold a key (Option, Command or Control) and press `I J K L` (or `H J K L` / `W A S D`) to send up, left, down, right in any app, so your hands stay on the home row. The hold key is used up, so `Shift` still selects and, with Option held, `Command` jumps to the line start/end. It is skipped in apps on the ignore list and while Click/Scroll mode is active. With Option as the hold key, ⌥I/J/K/L no longer type their special characters; with Command, ⌘I/J/K/L app shortcuts are taken over.

## Scroll Mode

Activate Scroll mode to find scrollable areas in the frontmost window.

- Arrow keys, plus the letters you pick under **Scroll keys** in the panel (`H J K L`, `I J K L` laid out like arrows, or `W A S D`): scroll the focused area. Add `Shift` to move ten times as far.
- `0`–`9`: Select a numbered scrollable area.
- `Tab` / `Ctrl+Y`: Cycle forward or backward through scrollable areas.
- `Escape`: Exit Scroll mode.

## Menu Bar Controls

The **Hackey** menu includes:

- **Activate Click Mode / Activate Scroll Mode:** Enter a navigation mode without using its shortcut.
- **Show Diagnostics:** Open the status window.
- **Run System Coverage Audit:** Inspect target coverage across supported applications and windows for diagnostics.
- **Toggle Labels-only Mode:** Disable text search and use only Option-modified badge selection.
- **Ignore/Un-ignore Current App:** Control whether HacKey activates over the current application.
- **Reload Settings:** Reload the settings file without restarting.
- **Reveal Settings File in Finder:** Locate the settings file.
- **Quit Hackey:** Stop the application.

## Settings

Settings are stored at `~/Library/Application Support/Hackey/settings.json`. The file is created with defaults on first launch.

Quit HacKey before editing, or use **Reload Settings** after saving changes. An invalid file is copied to `settings.json.invalid` before defaults are restored. Shortcuts need `command`, `option`, or `control`.

| Setting | Purpose |
|---|---|
| `clickActivationPrimary` | Primary Click-mode shortcut. |
| `clickActivationSecondary` | Secondary Click-mode shortcut. |
| `scrollActivation` | Scroll-mode shortcut. |
| `labelsOnlyMode` | Enable badge selection without text search. |
| `scrollSpeed` | Scroll distance in pixels per navigation keystroke. |
| `maxTargets` | Maximum targets displayed for a scan. |
| `ignoredBundleIDs` | Application bundle identifiers excluded from activation. |

Shortcut settings contain `key`, `keyCode`, and `modifiers`. Supported modifier names are `command`, `shift`, `option`, and `control`.

## Architecture

- **`AXElementScanner.swift`:** Traverses the frontmost application's Accessibility tree within depth, time, and node-count limits, filtering and deduplicating interaction targets.
- **`HackeyCore/`:** Platform-independent logic: mode state machine, settings, labels, geometry.
- **`HackeyCoordinator.swift`:** Connects `HackeyCore` to scanning, overlays, and input events.
- **`HotkeyMonitor.swift`:** Handles global shortcuts and captures navigation keystrokes through a `CGEventTap`.
- **`InteractionPerformer.swift`:** Performs clicks and scrolling using synthetic `CGEvent` input at target coordinates.
- **`OverlayManager.swift`:** Draws target-label overlays across screens.
- **`AppDelegate.swift`:** Handles application lifecycle and the menu bar interface.

## Known Limitations

- Labels may overlap in dense interfaces. Confirm the focused target before activating it.
- Accessibility coverage depends on the application's framework and implementation. Some Electron and custom-drawn interfaces may expose fewer actionable elements.
- Menu bar items and open menus are not scanned yet.
- Generated input can trigger real application actions. Use care around destructive controls and permission dialogs.

## Development Notes

- Keep generated `.build/` output out of version control; Swift regenerates it locally.
- Keep source, tests, and `Package.swift` together when building the project.
- The local `references/` folder is not part of this repository. Upstream inspiration is linked below rather than bundled.

## References

HacKey draws inspiration from:

- [Vimium](https://github.com/philc/vimium): Keyboard navigation for the browser.
- [vimac](https://github.com/nchudleigh/vimac): Vimium-style keyboard navigation for macOS.
- [homerow](https://github.com/nchudleigh/homerow): Keyboard-driven clicking and scrolling for macOS.

## Privacy and Project Scope

HacKey is intended for local personal use. It accesses application interface information through macOS Accessibility APIs to identify navigation targets.

The project has no license-key, payment, or telemetry functionality. This development version is not a packaged installer or a production-readiness guarantee.
