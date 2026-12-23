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
| Unplug display while active | Activate, unplug | No stray overlay |
