# Bug audit

Found by reading the code. "Verified by" is the test that covers the fix; "review" means no automated test yet.

| # | Severity | Bug | Fix | Verified by |
|---|---|---|---|---|
| 1 | High | Scroll events had no location, so the selected area was ignored; whatever sat under the pointer scrolled | Move the pointer to the focused area | E2E scroll |
| 2 | High | `H`/`L` sign looked inverted (Apple does not document it) | Swapped | E2E scroll right and left |
| 3 | High | All keys were swallowed while active, including Cmd+Tab and Cmd+Q | System shortcuts exit and pass through | `systemShortcutsExitAndPassThrough` |
| 4 | High | Mode stayed active after a mouse click or app switch, still eating keys | Both exit the mode | review |
| 5 | High | Without permission at launch, a passive monitor was installed forever and keys leaked until relaunch | Retry the event tap; no passive fallback | review |
| 6 | High | Any invalid or missing settings field overwrote the whole file with defaults | Per-field defaults; backup of invalid JSON | `SettingsTests` |
| 7 | High | Negative `maxTargets` crashed the app (`prefix` precondition) | Clamp values | `numbersAreClamped` |
| 8 | High | Top-left (AX) points compared with bottom-left (Cocoa) screen frames: labels lost on secondary displays | Convert screen frames first | `secondaryScreenConversion` |
| 9 | High | Child sorting re-read frames over IPC on every comparison, wasting the 700 ms scan budget | Read each frame once | review |
| 10 | Medium | Scan ran inside the event tap callback, risking tap timeout | Scan after the callback returns | E2E |
| 11 | Medium | A hung app could block each AX call for seconds | 0.25 s messaging timeout | review |
| 12 | Medium | `AXEnhancedUserInterface` set on every app, which breaks window managers | Only Chromium/Electron-style apps | review |
| 13 | Medium | `Ctrl+Y` relied on the character, which Control can change | Match by key code | `backwardCycleKeys` |
| 14 | Medium | Key-up events leaked for swallowed keys | Swallow the pair | review |
| 15 | Medium | Switching click to scroll kept stale query, targets and clip frame | Reset on switch | `switchingModeResetsState` |
| 16 | Medium | Scroll mode searched every window, only 6 levels deep | Focused window, 12 levels | E2E scroll |
| 17 | Medium | Overlay windows of unplugged displays stayed on screen | Order them out | review |
| 18 | Low | Digit above the area count jumped to the last area | Ignore it | `scrollAreaSelectionMovesPointer` |
| 19 | Low | Duplicate detection missed points across a bucket edge | Distance check | `nearbyDuplicatesCollapseAcrossBucketEdges` |
| 20 | Low | Badges at screen edges were cut off | Clamp inside the screen | `badgeStaysOnScreen` |
| 21 | Low | Labels followed element size, not position | Reading order | `readingOrder` |
| 22 | Low | A shortcut with no Command/Option/Control hijacked typing | Rejected | `shortcutWithoutModifierIsRejected` |
| 23 | Low | Keypad Enter did nothing | Handled | `clickModifiers` |
| 24 | Medium | On macOS 27.3, `AXIsProcessTrusted()` is true when only some apps are allowed, so Hackey could take the shortcut over an app it cannot control | Ask about the frontmost app, only on activation shortcuts (the check takes about 6 ms) | `ordinaryKeysSkipThePermissionCheck`; per-app grant: review |
| 25 | Medium | The end-to-end test hung forever: `pause()` resolved to the C function | Renamed the helper | E2E |
