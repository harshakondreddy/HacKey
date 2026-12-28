## What's new in 0.4.0
- **Check for Updates** in the panel: installs the newest release and relaunches HacKey.
- Shortcuts can use more keys (up to 3 keys plus any modifiers).
- Fixed: labels missing over full-screen apps, the washed-out panel on light wallpapers, and many smaller bugs.

## What's new in 0.3.3
- **Typing after a click:** in continuous mode, clicking a text field (search bar, address bar, text box) now leaves click mode so you can type straight away.

## What's new in 0.3.2
- **New look:** grouped glass-style cards with icons in the settings panel, soft keycap label badges, a green ring around the highlighted item, and the typed text in a pill at the bottom.
- **Appearance:** System / Light / Dark switch at the top of the panel; badges and panel follow it.
- **Bigger label letters:** new Label size setting (Small, Medium, Large; Medium by default).
- **Caps Lock works as Option:** optional switch in the panel (uses macOS's own `hidutil`, no extra permission).
- The panel now closes when you click outside it.
- Right-click (⇧Return) works in Notion, VS Code and other web-based apps; the labels move to the context menu once it opens.
- The "Hackey • CLICK • count" box is gone.

## Install

1. Download `HacKey-<version>.dmg` (or the `.zip`) below, open it and drag **HacKey** to **Applications**.
2. The first time, macOS says it could not verify HacKey. It is not malware (just not notarized, which needs a paid Apple account): click Done, then System Settings → Privacy & Security → **Open Anyway**. Details in the README.
3. Click the keyboard icon in the menu bar. HacKey asks for one permission: **Accessibility**.

Needs macOS 13 or later. Shortcuts: Click mode ⇧⌘K, Scroll mode ⇧⌘J. Change everything from the menu-bar panel.

**Updating:** use **Check for Updates** in HacKey's panel. Coming from 0.3.x, install this version by hand once and allow Accessibility again.

Verify the download: `shasum -a 256 -c SHA256SUMS`.
