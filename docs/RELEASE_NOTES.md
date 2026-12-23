## What's new in 0.3.1
- The overlay no longer shows the "Hackey • CLICK • count" box; only what you type appears.
- Right-click (⇧Return) now works in Notion, VS Code and other web-based apps, and after it HacKey waits for the context menu to appear so its items get labels.

## Install

1. Download `HacKey-<version>.dmg` (or the `.zip`) below, open it and drag **HacKey** to **Applications**.
2. The first time, macOS says it could not verify HacKey. It is not malware (just not notarized, which needs a paid Apple account): click Done, then System Settings → Privacy & Security → **Open Anyway**. Details in the README.
3. Click the keyboard icon in the menu bar. HacKey asks for one permission: **Accessibility**.

Needs macOS 13 or later. Shortcuts: Click mode ⇧⌘K, Scroll mode ⇧⌘J. Change everything from the menu-bar panel.

Because the build is ad-hoc signed, macOS forgets the Accessibility permission each time you install a newer version: remove HacKey from the Accessibility list with “−” and add it again.

Verify the download: `shasum -a 256 -c SHA256SUMS`.
