# Mac vs Windows parity

Sources: README, docs/FEATURES.md, docs/BUGS.md (1-58), docs/TEST_PLAN.md, docs/HANDOFF.md,
CHANGELOG and the Mac sources. Earlier chat sessions could not be opened from here.
Proof: `U:` unit test, `E:` end-to-end check on a Windows runner, `R:` code review only, `PC:` needs a real PC.
The feature-by-feature table with proofs is in [SPEC.md](SPEC.md#2-expectations-feature-by-feature).

## Gaps

| Gap | Mac | Windows | State |
|---|---|---|---|
| Caps Lock turns the arrow keys on and off (requested, HANDOFF "Open items") | **missing** | built | U: CapsLockCanSwitch... · E: Caps Lock switches the arrow keys |
| High-contrast themes | badges do not use system colours | built | E: high contrast (labels, panel) |
| Install / uninstall | drag to Applications | built (per user) | E: install; uninstall while running |
| Physical second monitor, Notion, Office, Teams | not verified | not verified | PC |

## Found by repeated runs, Windows only

| Problem | Fix | Proof |
|---|---|---|
| The first keystroke after start could take about 1 s on a loaded ARM machine; Windows may then drop the keyboard hook without a word | code is compiled before the first key; hooks are put back after any slow answer | E: repeated window tests on all three runners |
| Badges covered the first letters of links, small buttons and drop-down values, and landed on menu names | placed before the text; pushed badges avoid menus | U: APushedBadgeNeverLandsOnAMenuName · screenshots |
| The panel opened with the Appearance box highlighted | nothing is selected on open | screenshots |
| A very slow window (the Services console on Server 2025: about 193,000 elements, 2 minutes to read) held up labels in every app | each window gets a time limit; a slow one is read part by part, without the part that stays slow | E: Services |
| Scrolling with Alt held could light the app's menu bar, or leave a key down, when let go at the wrong moment | held keys stay lifted after a scroll; pressed again only for a following key | E: every pair of held keys, held scroll key, Alt+F after a scroll |
| After a pause, the next key could slip through to the app while HacKey put its keyboard hooks back for no reason | hooks are taken for dropped only if still silent on a second look | E: keys typed slowly, with a pause before each |
| As administrator the tray icon did not return after an Explorer restart; uninstall left the admin startup task; a standard account would have been switched to another user | message filter, elevated removal, refused for standard accounts | not reproducible on the runners |
| A stalled update download blocked further checks; a settings file locked at startup was overwritten with defaults | two-minute limit; nothing is written over an unread file | U: AFileThatCannotBeReadIsNeverWrittenOver |
| A late "came to the front" notice ended Click mode although the labelled app was still in front | the notice is checked against what is in front now | E: thirty Alt taps in a row |
| Clicking with Alt held could press Alt again after release and light the menu bar | held keys are read on the thread that hears them | E: Alt+letters pick a label |
| The first scan of a freshly started app could label only the taskbar | one more look before settling for that | E: first check of the run |
| Tree views: badges covered the first letters of each name | badge sits before the name | screenshot: Registry Editor |
| A shortcut taken over by scrolling could be recorded and never fire | refused, or reset with a notice | U: AShortcutThatNowScrollsCannotBeRecorded |
| An ordinary copy crashed when an administrator copy was running | shared objects grant the user | R |
| Starting elevated at sign-in would run a program any of the user's programs can replace | Open at login is never elevated; a task from an earlier build is turned into an ordinary entry | E: Run as administrator on and off; an elevated startup task from an earlier build |
| Charger plugged in closed the labels and could leave Alt down | only sleep and resume recover | R |
| Name search typed US punctuation on other layouts, and no digits on French | character comes from the key pressed; Shift+number types the digit | U: ShiftOnTheNumberRowTypesTheDigit |
| "Turn off in" for one Store app turned off all of them | the hosted app's own name is used | R |
| Continuous mode ended after a drop-down you cannot type into | only typing fields end it | R |
| A second tray click reopened the panel | it closes | E: Server 2022, icon on the taskbar |
| Setup-installed copy would ask SmartScreen again | the download mark is removed from the installed copy | E: first install |

## Mac bug history, checked against Windows

A fixed Mac bug is a use case. Numbers are docs/BUGS.md.

| Mac bugs | What must hold | Windows proof |
|---|---|---|
| 1, 2, 16, 18, 44 | Scrolling goes to the chosen area, right direction | E: scroll mode, Alt+; / Alt+' · U: ScrollAreaSelectionByDigit, ScrollAreasBiggestFirstWithoutEchoes |
| 3, 14, 34 | System shortcuts pass; key-ups swallowed; early Enter and held modifiers forgiven | U: ReturnPressedBeforeScanFinishesStillClicks, StillHeldShortcutModifiersAreForgivenForAMoment, RepeatsOfASwallowedKeyStaySwallowed |
| 4, 42 | Mouse click and app switch leave; own clicks do not | E: a mouse click leaves; continuous mode |
| 6, 7 | Bad settings file never loses or crashes | U: MissingAndWrongTypedFieldsFallBack, MissingFileWritesDefaultsAndBrokenFileIsBackedUp |
| 8, 17, 49 | Multiple displays, unplugged display, off-screen items | E: second display · U: BadgesStayOffTheContentAndOnScreen · PC: unplug |
| 9-11, 31, 41, 53 | Fast scans, hung apps, rapid toggling | E: 300 buttons, 150 rapid toggles · R: UI Automation timeouts |
| 13, 22, 23, 52, 57 | Shortcut rules | U: RecordingRefusesClashes, ShortcutWithout... · E: recording |
| 15, 47 | Mode switch resets; empty Enter does nothing | U: SwitchingModeResetsState, EnterWithNothingTypedDoesNotClickTheFirstLabel |
| 19-21, 26, 29, 36, 39, 40 | One badge per thing, placed beside it | U: DuplicatesAndReadingOrder, RowWithNameFieldKeepsOnlyTheOpenableThing, PackedBadgesNeverCoverEachOther |
| 27 | Enter on a file opens it | E: File Explorer |
| 28, 30 | Nothing for scrolled-out rows or scrollbar parts | E: nothing hidden is labelled · R |
| 32, 45, 46, 55 | Menus, tray, taskbar, right-click menus | E: menu-bar menu, right-click menu, menu taller than window, taskbar |
| 33, 54 | Never act on own panel; quit with a dialog open | E: shortcuts do nothing inside HacKey's own panel · R |
| 35, 48, 58 | Chromium/Electron first scan | E: Edge, VS Code |
| 37, 38 | Fuzzy and label typing order | U: FuzzyMatching..., TypingABadgeLabelSelectsThatElement |
| 50, 56 | Full-screen apps | E: a full-screen window |
| 51 | Panel readable in both themes | E: panel screenshots |
| 5, 24, 12, 25, 43 | macOS permission and build specifics | not applicable |

## Found on Windows, check on the Mac

Holding a key while the labels open made its release disappear, leaving it stuck down in the app
(found by the randomized test). Fixed on Windows. The Mac event tap follows the same pattern; not verified there.
