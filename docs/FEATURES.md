# HacKey: every feature and screen

Goal: do everything from the keyboard, without moving a hand to the mouse or the arrow keys.

## Screens and things that appear

| What | When | Notes |
|---|---|---|
| Menu-bar icon (keyboard + hand) | Always | Click: settings panel. Right-click: Quit |
| Settings panel (popover) | Click the icon | All settings, permission status, Restore defaults, Quit |
| Hint labels (small letter badges) | Click mode | One per clickable thing; drawn above pop-up menus |
| Scroll-area badges (digits 0-9) | Scroll mode | One per scroll area |
| Search text under the labels | Click mode, while typing | Shows what you typed |
| First-run permission alert | Only if Accessibility is missing | Explains the single permission, opens System Settings |
| Nothing else | | No Dock icon, no Settings window |

## Features

**Click mode** (default shortcut ⇧⌘K, and ⌥⌘K until you set your own): labels every clickable thing on screen: the front app's window, its menu bar and open menus, other apps' menu-bar icons, the Dock.
- Type letters that match a name (fuzzy: `dwnlds` finds Downloads) or a label, then Return.
- ⇧Return right-clicks, ⌘Return command-clicks, Return on a Finder file name double-clicks (opens it).
- Tab / Shift-Tab / Ctrl-Y move the highlight. ⌥+letters pick a label directly. Delete edits. Esc leaves.
- Return with nothing typed does nothing (it used to click the first label).
- Open menus (right-click or menu bar) take over: only their items are labelled.
- Settings: Search by name, Press Return to click (off = clicks by itself 0.4 s after you stop typing when one match is left), Continuous mode (stay in Click mode after each click until Esc).

**Scroll mode** (hidden and off; set `"scrollModeEnabled": true` in settings.json, then ⇧⌘J): digits pick a scroll area (biggest is 0). `H J K L`, `I J K L` or `W A S D` (your choice) and the arrow keys scroll; ⇧ goes 10x. Settings: scroll keys, speed. Falls back to scrolling the window when an app has no scroll area.

**Arrow keys while typing** (off by default): hold Option, Command or Control and press I J K L (or H J K L / W A S D) to send arrow keys in any app; ⇧ selects, ⌘ jumps. Skipped in Click/Scroll mode and in apps you turned HacKey off for.

**General**: change both shortcuts (any of ⇧ ⌥ ⌃ ⌘ with up to 3 keys, or a function key; bare letters, system shortcuts and clashes are refused), Check for Updates, Open at login, Turn off in the app you were just using, Restore defaults, one-permission status (flags unneeded Screen Recording / Input Monitoring).

**Safety rules**: ⌘/⌃ combos and ⌘Tab leave the mode and pass through; clicking with the mouse or switching apps ends the mode; the shortcut never activates inside HacKey's own panel; a second copy of the app quits at once.

## Known limits

- Things scrolled out of view cannot be picked by name (only what is on screen is scanned).
- Electron apps (Notion, Claude, VS Code) show little for a split second right after they are first opened.
- Secure input (password fields, some terminals with Secure Keyboard Entry) hides keys from every keyboard tool.
