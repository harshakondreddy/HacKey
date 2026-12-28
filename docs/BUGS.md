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
| 26 | High | Finder list view: every file got two badges (the row and its name field); the row's badge sat at the far right, 700pt from the name, and its centre click landed in the Size column | Drop the row when its name field is a target; badges anchor at the left edge of wide elements | `finderRowWithNameFieldKeepsOnlyTheField`; Finder dump of /Applications |
| 27 | High | Single click on a Finder name field selects, and a second click starts a rename; it never opened the file | Name fields that support AXOpen are double-clicked | `finderNameFieldOpensWithDoubleClick` |
| 28 | Medium | Rows scrolled out of their scroll area but still inside the window (under the toolbar or status bar) got badges | Clip to the enclosing scroll area; target centre must be inside the clip | Finder dump (rows end at the scroll area edge) |
| 29 | Medium | Sidebar rows with a button of the same name (System Settings) got two badges | Drop a button that only repeats its row's name | `buttonEchoingItsRowNameIsDropped` |
| 30 | Medium | Scrollbar page buttons got badges | Skip scrollbars | Finder dump |
| 31 | High | Scan ran on the main thread and read ~12 attributes per element | One batched read per element, background thread, fan-out over upper tree levels | Finder dump: 460 nodes, about 430ms debug |
| 32 | Medium | Only the frontmost window was labelled; the menu bar and status icons were not reachable | Add the app's menu bar and all apps' menu-bar icons (Dock when not auto-hidden) | Finder and System Settings dumps |
| 33 | Medium | Pressing the shortcut while HacKey's own window had focus scanned that window | Ignore our own bundle | review |
| 34 | High | A Return pressed before the scan finished was dropped; held ⌘⇧ after the shortcut turned the first letters into app shortcuts (Finder: ⌘⇧O opens Documents) | Remember an early Return; ignore the held activation modifiers for 0.9s | `returnPressedBeforeScanFinishesStillClicks`; keystroke runs in Finder |
| 35 | High | Electron apps (Claude, ...) exposed almost nothing: web-content mode was keyed to a name list | Detect Electron/Chromium from the app's frameworks | Claude: 23 -> 72 targets |
| 36 | High | A click at an element's centre could land on a neighbour; badges nudged downward looked like they belonged to the next row | Use the element's own AXPress / AXOpen first, coordinates only as fallback; nudge badges sideways | Finder, Chrome keystroke runs |
| 37 | Medium | Search was substring only | Fuzzy ranking (exact, prefix, word start, substring, initials, close letters in order) | `fuzzyMatching`, `fuzzyPrefersCloserMatches` |
| 38 | High | Typing a badge's letters searched names instead of selecting the labelled element (Chrome: "du" clicked a name match, not the "DU" tab) | Exact badge label ranks first, names next, label prefixes last | `typingABadgeLabelSelectsThatElement`; Chrome tab runs |
| 39 | Medium | Badges on small stacked controls sat on the boundary with the neighbour (Chrome vertical tabs), looking like they belonged to the wrong one | Small elements: badge at the centre; wide: start of first line | Chrome dump |
| 40 | Medium | Finder column view: each item had a group badge and a name-field badge | Drop a group that contains its name field | `finderColumnViewGroupAroundANameFieldIsDropped`; column dump 105 -> 79 targets |
| 41 | Medium | Every scan asked ~70 processes for menu-bar icons | Cache processes with none; warm the cache at launch | scan timing in app log |
| 42 | Medium | In continuous mode our own synthetic click ended the mode (the mouse-down hook treated it as the user's) | Stamp our events and ignore them | review; continuous run in Chrome |
| 43 | Medium | Settings window rendered as an empty title bar | Removed it; all settings live in the menu-bar menu, with a Permissions check and recordable Shift/Option/Fn shortcuts | user report |
| 44 | Medium | Scroll mode: huge off-screen list rects put the pointer outside the pane; duplicate web/scroll areas; no area at all in some apps | Clip to the visible pane, drop echoes, biggest pane first, fall back to the window; added arrows, d/u, g/⇧G | `--dump-scroll` on Finder/Chrome |
| 45 | High | After a right-click, the menu's labels were drawn behind the menu, and the page behind it was labelled too | Overlay above pop-up menus; while a menu is open only its items (no separators) are labelled | Chrome and Finder right-click, `--dump-targets` |
| 46 | High | An open menu-bar menu (View, Shell…) was not scanned, so its items could not be picked by name | Read the items of the menu that is open under its bar item |
| 47 | Medium | Return with nothing typed clicked the first label (the Apple menu) | Ignore it unless something is typed or chosen with Tab |
| 48 | Medium | The first scan of an Electron app (Notion, VS Code) found only its menu bar | Ask for the accessibility tree as soon as the app comes forward, and rescan once when a Chromium app looks empty |
| 49 | Low | Full-screen apps' hidden toolbars (above the screen) got labels | Drop targets that are off every screen |

## 0.4.0

| # | Bug | Fix |
|---|---|---|
| 50 | Labels appeared on the desktop Space instead of over a full-screen app | Non-activating panel that joins full-screen Spaces |
| 51 | Menu-bar panel washed out on a light theme and wallpaper | Opaque background, darker captions |
| 52 | Shortcuts took only two keys | Up to 3 ordinary keys plus modifiers, clash and system-shortcut checks |
| 53 | Rapid toggling queued scans and left HacKey busy | Superseded scans are skipped |
| 54 | Quit signal ignored while an alert was open | Signals handled off the main thread |
| 55 | Right-click menu items outside the window had no labels | Menus are not clipped to the window |
| 56 | No labels in full-screen plain-text TextEdit | Removed the menu-bar filter that dropped every target |
| 57 | The old alternate click shortcut stayed active after setting a new one | A new shortcut replaces both |
| 58 | First scan of a Chromium app could find only the menu bar | Wait for its accessibility tree |

Later 0.4.0 changes are listed in [CHANGELOG.md](../CHANGELOG.md).
