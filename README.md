# HacKey

[![Release](https://img.shields.io/github/v/release/harshakondreddy/HacKey)](https://github.com/harshakondreddy/HacKey/releases/latest)
![macOS 13+](https://img.shields.io/badge/macOS-13%2B-blue)
![Swift 6](https://img.shields.io/badge/Swift-6-orange)
![Dependencies: none](https://img.shields.io/badge/dependencies-none-brightgreen)

Click, scroll and move the cursor on a Mac without leaving the keyboard. HacKey puts small letter labels on everything clickable in the app in front of you (and in the menu bar, open menus, status icons and the Dock). Type a name or a label, press Return, done. Think Shortcat, Vimium or Homerow, for every app.

**[⬇ Download the latest release (HacKey.dmg)](https://github.com/harshakondreddy/HacKey/releases/latest)**, open it and drag HacKey to Applications. Every release file is listed on the [Releases page](https://github.com/harshakondreddy/HacKey/releases).

- **Fast:** a scan takes roughly 50 to 500 ms, depending on the app.
- **Fuzzy:** `dwnlds` finds *Downloads*, `ss` finds *System Settings*.
- **One permission:** Accessibility. No screen recording, no input monitoring, no telemetry. The network is used only when you click Check for Updates.
- **Lives in the menu bar:** every setting is a switch or pop-up in one panel.

> Status: early release (0.4). Accessibility coverage varies by app; see [Known limits](#known-limits).

## Screenshots

HacKey follows the system appearance: light badges in Dark Mode, dark badges in Light Mode, and a panel that switches with the system.

| Dark Mode | Light Mode |
|---|---|
| ![Labels, dark](docs/images/labels-dark.png) | ![Labels, light](docs/images/labels-light.png) |
| ![Panel, dark](docs/images/panel-dark.png) | ![Panel, light](docs/images/panel-light.png) |

`Downloads` is the highlighted match for the typed text `downl`. The arrow-key section and the app icon:

| Arrow keys on | App icon |
|---|---|
| ![Arrow keys section](docs/images/panel-arrows.png) | ![Icon](docs/images/icons.png) |

These images are rendered by HacKey itself (`Hackey --write-panel-preview`, `--write-labels-preview`), not screen captures, because HacKey never asks for the Screen Recording permission.

## Install

1. Download **HacKey-x.y.z.dmg** (or the `.zip`) from the [Releases page](https://github.com/harshakondreddy/HacKey/releases) and drag **HacKey** to **Applications**.
2. First launch: macOS will say it could not verify HacKey. See [First launch warning](#first-launch-warning-read-this) below. It takes 30 seconds.
3. Click the keyboard icon in the menu bar. HacKey explains and asks for **Accessibility**. Turn HacKey on in the list that opens.
4. Press `⇧⌘K`, type a name, press Return.

Needs macOS 13 (Ventura) or later.

**Updating:** click **Check for Updates** in the panel (or right-click the menu-bar icon). HacKey downloads the newest release, checks it, replaces itself and relaunches. Releases signed with the project certificate (see [Releasing](#releasing)) keep the Accessibility grant; ad-hoc signed releases do not, so after those remove HacKey from the Accessibility list with “−” and add it again with “+”.

## First launch warning (read this)

The first time you open HacKey, macOS shows **“HacKey.app” Not Opened: Apple could not verify “HacKey.app” is free of malware.**

**This is not malware and the warning can be ignored.** HacKey is free and open source: every line is in this repository, and you can build it yourself. macOS shows the message because the app is not *notarized*, which needs a paid Apple Developer account ($99 a year). I have not bought one for a free hobby project, so Apple has not scanned the app. That is the only reason for the warning.

To open it:
1. In the warning, click **Done** (not “Move to Trash”).
2. Open **System Settings → Privacy & Security**, scroll to the Security section, find the line about HacKey being blocked and click **Open Anyway**. Confirm with your password or Touch ID, then click **Open**.
3. Prefer Terminal? One line does the same: `xattr -dr com.apple.quarantine /Applications/HacKey.app`, then open HacKey as usual.
4. When HacKey asks, turn it on under **Privacy & Security → Accessibility** (macOS 27.3 and later: **System & App Protection Override**).

You only do this once per install. After an update you also need to switch HacKey off and on again in the Accessibility list, because the unsigned build looks like a new app to macOS. Want proof of what you downloaded? Run `shasum -a 256 HacKey-<version>.dmg` and compare with `SHA256SUMS` on the Releases page, or read the code and build it yourself (see [Set up from scratch](#set-up-from-scratch)).

## Using it

| Action | Default shortcut |
|---|---|
| Click mode on/off | `⇧⌘K` (also `⌥⌘K` until you set your own) |

### Click mode
Labels appear. Then:

- **Type** part of a name (fuzzy) or a label's letters. The best match is highlighted.
- **Return** clicks it. **⇧Return** right-clicks. **⌘Return** command-clicks (open a link in a new tab). In Finder, Return on a file name opens it.
- **Tab / ⇧Tab / Ctrl+Y** move the highlight. **⌥ + letters** pick a label directly. **Delete** edits what you typed.
- **Esc** leaves. A mouse click, switching apps, or ⌘/⌃ shortcuts also leave (and the shortcut still reaches the app).
- Open menus take over: after you open a menu (right-click or menu bar), only its items are labelled.
- Return with nothing typed does nothing.

### Scroll while typing (optional)
Press ⌥; to scroll up and ⌥' to scroll down (instead of typing … and æ), record your own shortcuts, or hold two modifiers with letters, to scroll whatever is under the pointer, without entering a mode. Off by default.

**Use Option key for HacKey** (optional): press and release Option by itself to show the letters; press it again to hide them.

### Arrow keys while typing (optional)
Hold Option, Command or Control and press `I J K L` (or `H J K L` / `W A S D`) to send arrow keys in any app, so your hands stay on the home row. ⇧ selects text; with Option held, ⌘ jumps to the line start or end. Off by default. Option takes over ⌥I/J/K/L (special characters), Command takes over ⌘I/J/K/L; the panel tells you which.

## Settings panel
Click the menu-bar icon (right-click for Quit).

| Section | What you can change |
|---|---|
| Click mode | **Shortcut**: Click it, hold any of ⇧ ⌥ ⌃ ⌘, press up to 3 keys together and let go (or a function key alone). Bare letters, ⌘Q, ⌘Tab, ⌘C and the like, and clashes are refused. ↺ resets. A several-key shortcut also takes over its first keys (⌘⇧K+J stops ⌘⇧J reaching apps). **Search by name** (off: labels only, a full label clicks at once). **Press Return to click** (off: HacKey clicks by itself 0.4 s after you stop typing, once one match is left; ⇧Return still right-clicks). **Continuous mode** (stay in Click mode after each click or app switch, until Esc). |
| Scrolling | Scroll while typing: on/off, speed, hold keys or your own shortcuts. |
| Arrow keys while typing | On/off, hold key, letters. |
| Top of the panel | **Appearance**: System (follows macOS), Light or Dark, for the panel and the badges. |
| General | **Label size** (Small, Medium, Large letters in the badges). **Caps Lock works as Option** (remaps Caps Lock with macOS's own `hidutil`, needs no extra permission; undone when you turn it off or quit HacKey, or restart the Mac). Open at login. Turn HacKey off in the app you were just using. |
| Footer | Accessibility status, a note if unneeded permissions are on, Restore defaults, Quit. |

Settings live in `~/Library/Application Support/Hackey/settings.json` (created on first launch; an invalid file is copied to `settings.json.invalid` before defaults return). Keys: `clickActivationPrimary`, `clickActivationSecondary`, `scrollActivation`, `labelsOnlyMode`, `returnToClick`, `continuousMode`, `scrollKeys` (`vim`/`ijkl`/`wasd`), `scrollSpeed`, `appearance` (`system`/`light`/`dark`), `labelSize` (`small`/`medium`/`large`), `capsLockAsOption`, `arrowLayerEnabled`, `arrowHold` (`option`/`command`/`control`), `arrowKeys`, `maxTargets`, `ignoredBundleIDs`. Quit HacKey before editing the file by hand.

The full feature and screen list is in [docs/FEATURES.md](docs/FEATURES.md).

## Security and permissions

**HacKey asks for exactly one permission: Accessibility.** Nothing else.

| Permission | Needed? | Why |
|---|---|---|
| Accessibility | **Yes** | Read the buttons, fields and menus of other apps (`AXUIElement`), listen for your shortcut and typed letters (a keyboard event tap), and post the click, scroll or key you chose. |
| Screen Recording | No | HacKey never captures pixels; labels are drawn from element positions. |
| Input Monitoring | No | The event tap works with Accessibility alone. If it shows as on for HacKey, you can turn it off. |
| Full Disk Access, Automation, Camera, Microphone, Location, Contacts … | No | Never requested. |

**What HacKey does with that access**
- Reads element titles, roles and positions of the app in front, only while a mode is on, only to draw labels and match what you type. They stay in memory and are dropped when the mode ends.
- While a mode is on it sees your keystrokes to match them. Outside a mode it only watches for your shortcut and discards everything else. Keys are never stored or sent anywhere.
- Writes only one file: `~/Library/Application Support/Hackey/settings.json` (your switches and shortcuts, no personal data).
- No analytics, no crash reporting, no log files, no accounts. The only network code is `Updater.swift`, which contacts GitHub when you click Check for Updates.

**Risks to know**
- Accessibility lets an app control your Mac. Only grant it to software you trust; the code is here to read.
- Release builds are **not notarized** and are **ad-hoc signed** (no paid Apple Developer ID yet), so macOS shows a warning on first open (see [First launch warning](#first-launch-warning-read-this)) and forgets the grant after an update. Verify a download before opening it: `shasum -a 256 -c SHA256SUMS` next to the file, or build from source.
- A click HacKey sends is a real click. Check the highlight before pressing Return on destructive controls.
- Secure input fields (passwords) are invisible to HacKey by design of macOS.

**macOS 27.3 and later is different.** There the Accessibility list is only for apps with an Accessibility designation (screen readers and the like), so HacKey is not listed in it. HacKey is allowed through **System & App Protection Override** instead. That screen is broader than HacKey needs: it lists things such as hidden photos and browsing history, and it cannot be narrowed to one row. HacKey's code does not use any of that (it reads button names and positions, and has no network code), but macOS would permit it. Only allow it if you trust the code, which you can read here. On macOS 26 and earlier, the plain Accessibility list applies.

**Granting and revoking.** First launch opens the prompt; or go to **System Settings → Privacy & Security → Accessibility** (on macOS 27.3 and later: **System & App Protection Override**), switch HacKey on. To revoke, switch it off or remove it with “−”; HacKey then shows “Accessibility off” in its panel and does nothing. Resetting from a terminal: `tccutil reset Accessibility com.hackey.app`.

## How it works

1. **Trigger.** A global keyboard event tap (needs only Accessibility) waits for your shortcut.
2. **Scan.** HacKey asks the frontmost app's Accessibility tree for clickable elements (buttons, links, fields, rows, tabs, menu items), plus the menu bar, status icons and Dock. It reads in parallel batches, clips to what is visible, and handles Finder, Chromium/Electron apps (it switches on their accessibility tree) and open menus specially.
3. **Label.** Each element gets a letter label (`A`, `S`, `D` … then pairs). A transparent overlay window above everything draws the badges.
4. **Match.** What you type is fuzzy-matched against element names and label letters; the best match is highlighted. A pure state machine in `HackeyCore` (`Session`) decides what each key does and is unit tested.
5. **Act.** Return performs the press: the Accessibility `AXPress` action when available, otherwise a synthetic mouse click at the element's centre. Scroll and arrow-key events are posted the same way, stamped with a marker so HacKey ignores its own events.
6. **Finish.** The overlay disappears; in continuous mode the scan repeats for the new screen.

## Set up from scratch

Everything needed to go from a clean Mac to a running, development copy.

### 1. Requirements
| Need | Version | How |
|---|---|---|
| macOS | 13 Ventura or later (developed on 27.x) | – |
| Xcode Command Line Tools (Swift compiler, `codesign`, `hdiutil`) | Swift 6.x | `xcode-select --install` (full Xcode also works) |
| git | any | included with the tools above |

No package managers, no third-party libraries: the Swift package has no external dependencies. Check with `swift --version`.

### 2. Get the code and run it
```bash
git clone https://github.com/harshakondreddy/HacKey.git
cd HacKey
swift build           # first build takes a minute
swift test            # all unit tests should pass
swift run             # starts HacKey with a menu-bar icon
```
`swift run` is attributed to your terminal app, so macOS asks you to give **Terminal** (or iTerm, VS Code…) the Accessibility permission. For a normal install use the app bundle instead:

### 3. Build the app and install it
```bash
scripts/build-app.sh                 # creates build/HacKey.app
open build/HacKey.app                # or: cp -R build/HacKey.app /Applications/
```
Click the menu-bar icon, follow the Accessibility prompt and switch HacKey on. Press `⇧⌘K`.

### 4. (Recommended) a signing certificate, so the grant survives rebuilds
Without it, every rebuild changes the app's identity and macOS asks again.
1. Open **Keychain Access → Certificate Assistant → Create a Certificate…**
2. Name: `HacKey Local Signing`, Identity Type: *Self Signed Root*, Certificate Type: *Code Signing*. Create.
3. Run `scripts/build-app.sh` again. The last line says `Signed with: HacKey Local Signing`. Grant Accessibility once more; it now stays.

Use another certificate with `HACKEY_SIGN_IDENTITY="Your Certificate Name" scripts/build-app.sh`.

### 5. Package a release locally
`scripts/package.sh` writes `dist/HacKey-<version>.dmg`, `.zip` and `SHA256SUMS`. The version comes from the `VERSION` file.

### Troubleshooting
| Symptom | Fix |
|---|---|
| Nothing happens on `⇧⌘K` | Check the panel footer says Accessibility is on. Quit and relaunch after granting. Another app may own the shortcut: record a new one in the panel. |
| Granted, but it asks again after a rebuild | You built ad-hoc; do step 4. |
| “Not Opened / could not verify” | Privacy & Security → Open Anyway, or `xattr -dr com.apple.quarantine HacKey.app`. |
| Second launch does nothing | A copy is already running (menu-bar icon). Quit it first. |
| Few labels in an Electron app | Wait a moment after the app opens and press the shortcut again. |
| Keys ignored in a password field | Secure input hides keystrokes from every keyboard tool. |

## Build from source

Needs macOS 13+, Xcode command line tools (Swift 6).

```bash
swift build            # debug build
swift run              # run it (keep the terminal open for diagnostics)
swift test             # unit tests (also run on Linux in CI)
scripts/build-app.sh   # build/HacKey.app, a menu-bar app
scripts/package.sh     # dist/HacKey-<version>.dmg + .zip + SHA256SUMS
```

**Keep the Accessibility grant across rebuilds:** `build-app.sh` signs with a certificate named “HacKey Local Signing” if you have one (Keychain Access → Certificate Assistant → Create a Certificate → type *Code Signing*), or any identity in `HACKEY_SIGN_IDENTITY`. Without one it signs ad-hoc and macOS forgets the grant each rebuild. `package.sh` signs ad-hoc unless `HACKEY_SIGN_IDENTITY` is set.

Quit a running HacKey (menu-bar icon → right-click → Quit) before relaunching a new build: a second copy quits at once.

### Tests
| Command | Checks | Needs |
|---|---|---|
| `swift test` | Keyboard logic, settings, labels, geometry (`HackeyCore`) | macOS or Linux |
| `scripts/e2e.sh` | The real app against a fixture window | macOS desktop, Accessibility for the built binaries |
| `scripts/e2e-app.sh` | The same, packaged as an app | Accessibility for `.build/HackeyE2E.app` |

CI (`.github/workflows/ci.yml`) runs them when started from the Actions tab. See [docs/TEST_PLAN.md](docs/TEST_PLAN.md) (manual cases per app) and [docs/BUGS.md](docs/BUGS.md) (every bug found and its fix).

## Releasing
The pipeline in `.github/workflows/release.yml` builds, tests, packages and publishes a release:

```bash
echo 0.3.1 > VERSION            # bump
git commit -am "Release 0.3.1" && git tag v0.3.1
git push origin main v0.3.1     # the tag starts the pipeline
```

A few minutes later **HacKey-0.3.1.dmg**, **.zip** and **SHA256SUMS** appear on the Releases page, with the install notes from `docs/RELEASE_NOTES.md`. Run it by hand from the Actions tab to only build and download the files as an artifact.

**Keeping users' permission across updates:** run `scripts/setup-signing.sh` once on your Mac. It creates a self-signed certificate and stores it as the `SIGNING_P12` secrets; the release workflow then signs with it, and the updater only installs builds signed by the same certificate. Without it, releases are ad-hoc signed and only the download's checksum is checked.

Not done yet: Developer ID signing and notarization (needs a paid Apple Developer account; once you have one, sign in `package.sh` and add `notarytool` to the workflow, which also removes the first-launch warning and the re-grant on update).

## Architecture
- `Sources/HackeyCore/`: pure logic, no AppKit: the session state machine (`Session`), settings, fuzzy matching, labels, geometry.
- `Sources/Hackey/`: the app. `AXElementScanner` reads the Accessibility tree (batched, parallel, with per-app handling for Finder, Chromium/Electron and menus); `HotkeyMonitor` is the global key tap; `InteractionPerformer` posts clicks, scrolls and keys; `OverlayManager` draws the labels; `PanelView` is the settings panel; `AppDelegate` is the menu-bar item.
- `Sources/HackeyE2E/`: a fixture window used by the end-to-end test.

## Known limits
- Only what is on screen can be picked by name; things scrolled out of view cannot.
- Electron apps (Notion, VS Code, Claude) show little for a moment right after they first open.
- Secure input (password fields, Terminal's Secure Keyboard Entry) hides keys from every keyboard tool, including HacKey.
- Labels can overlap in very dense interfaces. Synthetic clicks can trigger real actions: check the highlight before pressing Return on destructive controls.
- Accessibility coverage depends on each app; some custom-drawn interfaces expose few elements.

## Contributing and security
See [CONTRIBUTING.md](CONTRIBUTING.md) to report a problem or send a change, [SECURITY.md](SECURITY.md) to report a vulnerability privately, and [CHANGELOG.md](CHANGELOG.md) for what changed in each release.

## References
Inspired by [Shortcat](https://shortcat.app), [Vimium](https://github.com/philc/vimium), [vimac](https://github.com/nchudleigh/vimac) and [Homerow](https://www.homerow.app).

## License
[MIT](LICENSE)
