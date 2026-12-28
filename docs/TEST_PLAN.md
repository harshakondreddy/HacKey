# Test plan

## Automated

| Layer | Runs on | Covers |
|---|---|---|
| `Tests/HackeyCoreTests` | Linux and macOS | Mode switching, search ranking, label typing, click kinds, shortcut pass-through, scroll deltas, settings load/clamp/backup, labels, coordinate math |
| `Sources/HackeyE2E` | macOS | Search+Return clicks a button; keys blocked while active; Escape restores typing; scroll in all four directions |

## Manual (not automated: CI has one display and no third-party apps)

| Case | Steps | Expected |
|---|---|---|
| Second display | Put a window on it, activate click mode | Badges sit on the controls |
| Permission granted late | Launch without permission, then grant | Shortcuts work without relaunch |
| Cmd+Tab while active | Activate, press Cmd+Tab | App switches, overlay gone |
| Mouse click while active | Activate, click elsewhere | Overlay gone, typing works |
| Chrome / VS Code | Activate click mode | Links and buttons are labelled |
| Finder icon view | Label an icon | Opens (double-click) |
| Full-screen Chrome | New tab, full screen, press the shortcut | Labels on the page, not on another Space |
| Long context menu | Short Finder window, right-click a folder near the top | Items past the window edge are labelled |
| Unplug display while active | Activate, unplug | No stray overlay |

## Finder and system targets (manual, needs Accessibility)

Run `.build/debug/Hackey --dump-targets` with the app in front (`open -a Finder /Applications` first). It prints each target's label, role, title and frame, then the node count and scan time. Check: one label per file, no `AXRow` where an `AXOpenableName` exists, nothing outside the scroll area, `AXMenuBarItem` entries for the menu bar and status icons. Repeat in list, icon, column and gallery views (not yet checked: only list view and System Settings were verified).

## Settings, modes and shortcuts (manual, needs Accessibility)

Drive the menu-bar panel (a popover) through Accessibility: press the status item, then walk its `AXPopover` (switches are `AXCheckBox`, pop-ups `AXPopUpButton`); `Hackey --write-panel-preview out.png` renders the layout without Screen Recording:

| Check | How | Expected |
|---|---|---|
| Record a shortcut | Press a shortcut button, send the new combo | Button shows it; `settings.json` has it; the old combo no longer activates, the new one does |
| Search by name off | Toggle; trigger; type a name, then a badge's letters | Names ignored; a complete label clicks at once |
| Continuous mode | Toggle; trigger; type a label; type another label | Mode stays on and re-scans after each click; `Escape` leaves it |
| Finder views | `Cmd+1/2/3/4` then `--dump-targets` | One label per item in icon, list and column view; no `AXRow`/`AXGroup` where an `AXOpenableName` exists |
| Press Return to click off | Switch it off; trigger; type a name with one match (e.g. `frmt` in TextEdit); wait 0.4s | Clicks without Return; several matches wait; Return and ⇧Return still click / right-click |
