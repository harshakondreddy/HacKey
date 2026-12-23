# HacKey

Click, scroll and move the cursor on a Mac without leaving the keyboard. HacKey puts small letter labels on everything clickable in the app in front of you (and in the menu bar, open menus, status icons and the Dock). Type a name or a label, press Return, done. Think Shortcat, Vimium or Homerow, for every app.

- **Fast:** a scan takes roughly 50 to 500 ms, depending on the app.
- **Fuzzy:** `dwnlds` finds *Downloads*, `ss` finds *System Settings*.
- **One permission:** Accessibility. No screen recording, no input monitoring, no network, no telemetry.
- **Lives in the menu bar:** every setting is a switch or pop-up in one panel.

> Status: early release (0.3). Accessibility coverage varies by app; see [Known limits](#known-limits).

## Install

1. Download **HacKey-x.y.z.dmg** (or the `.zip`) from the [Releases page](https://github.com/harshakondreddy/HacKey/releases) and drag **HacKey** to **Applications**.
2. First launch: **right-click HacKey → Open → Open**. The build is not notarized by Apple, so a plain double-click is refused once. (Or: `xattr -dr com.apple.quarantine /Applications/HacKey.app`.)
3. Click the keyboard icon in the menu bar. HacKey explains and asks for **Accessibility**. Turn HacKey on in the list that opens.
4. Press `⇧⌘K`, type a name, press Return.

Needs macOS 13 (Ventura) or later.

**Updating:** release builds are ad-hoc signed, so macOS forgets the Accessibility grant when you install a newer version. Remove HacKey from the Accessibility list with “−”, add it again with “+”. Building it yourself with a stable certificate avoids this (see [Build from source](#build-from-source)).

## Using it

| Action | Default shortcut |
|---|---|
| Click mode on/off | `⇧⌘K` (also `⌥⌘K`) |
| Scroll mode on/off | `⇧⌘J` |

### Click mode
Labels appear. Then:

- **Type** part of a name (fuzzy) or a label's letters. The best match is highlighted.
- **Return** clicks it. **⇧Return** right-clicks. **⌘Return** command-clicks (open a link in a new tab). In Finder, Return on a file name opens it.
- **Tab / ⇧Tab / Ctrl+Y** move the highlight. **⌥ + letters** pick a label directly. **Delete** edits what you typed.
- **Esc** leaves. A mouse click, switching apps, or ⌘/⌃ shortcuts also leave (and the shortcut still reaches the app).
- Open menus take over: after you open a menu (right-click or menu bar), only its items are labelled.
- Return with nothing typed does nothing.

### Scroll mode
Digits pick a scroll area (the biggest one is 0). Scroll with the arrow keys or the letters you chose (`H J K L`, `I J K L` or `W A S D`). Hold ⇧ to go ten times as far. Apps with no scroll area scroll the window.

### Arrow keys while typing (optional)
Hold Option, Command or Control and press `I J K L` (or `H J K L` / `W A S D`) to send arrow keys in any app, so your hands stay on the home row. ⇧ selects text; with Option held, ⌘ jumps to the line start or end. Off by default. Option takes over ⌥I/J/K/L (special characters), Command takes over ⌘I/J/K/L; the panel tells you which.

## Settings panel
Click the menu-bar icon (right-click for Quit).

| Section | What you can change |
|---|---|
| Shortcuts | Click and Scroll shortcuts. Click one, press the new keys (⇧ ⌥ ⌃ ⌘ with a key, or a function key; a bare letter is refused). ↺ resets. |
| Click mode | **Search by name** (off: labels only, a full label clicks at once). **Press Return to click** (off: HacKey clicks by itself 0.4 s after you stop typing, once one match is left; ⇧Return still right-clicks). **Continuous mode** (stay in Click mode after each click, until Esc). |
| Scroll mode | Scroll keys, speed. |
| Arrow keys while typing | On/off, hold key, letters. |
| General | Open at login. Turn HacKey off in the app you were just using. |
| Footer | Accessibility status, a note if unneeded permissions are on, Restore defaults, Quit. |

Settings live in `~/Library/Application Support/Hackey/settings.json` (created on first launch; an invalid file is copied to `settings.json.invalid` before defaults return). Keys: `clickActivationPrimary`, `clickActivationSecondary`, `scrollActivation`, `labelsOnlyMode`, `returnToClick`, `continuousMode`, `scrollKeys` (`vim`/`ijkl`/`wasd`), `scrollSpeed`, `arrowLayerEnabled`, `arrowHold` (`option`/`command`/`control`), `arrowKeys`, `maxTargets`, `ignoredBundleIDs`. Quit HacKey before editing the file by hand.

The full feature and screen list is in [docs/FEATURES.md](docs/FEATURES.md).

## Permissions and privacy
HacKey reads other apps' interface (buttons, fields, menus) through the macOS Accessibility API and sends clicks and keys. Everything stays on your Mac: no network access, no logging to disk, no telemetry, no accounts. On macOS 27.3 and later the entry is under **System Settings → Privacy & Security → System & App Protection Override**; before that, under **Accessibility**.

## Build from source

Needs macOS 13+, Xcode command line tools (Swift 6).

```bash
swift build            # debug build
swift run              # run it (keep the terminal open for diagnostics)
swift test             # unit tests (also run on Linux in CI)
scripts/build-app.sh   # build/HacKey.app, a menu-bar app
scripts/package.sh     # dist/HacKey-<version>.dmg + .zip + SHA256SUMS
```

**Keep the Accessibility grant across rebuilds:** `build-app.sh` signs with a certificate named “HacKey Local Signing” if you have one (Keychain Access → Certificate Assistant → Create a Certificate → type *Code Signing*), or any identity in `HACKEY_SIGN_IDENTITY`. Without one it signs ad-hoc and macOS forgets the grant each rebuild. `package.sh` always signs ad-hoc so release files do not depend on your machine.

Quit a running HacKey (menu-bar icon → right-click → Quit) before relaunching a new build: a second copy quits at once.

### Tests
| Command | Checks | Needs |
|---|---|---|
| `swift test` | Keyboard logic, settings, labels, geometry (`HackeyCore`) | macOS or Linux |
| `scripts/e2e.sh` | The real app against a fixture window | macOS desktop, Accessibility for the built binaries |
| `scripts/e2e-app.sh` | The same, packaged as an app | Accessibility for `.build/HackeyE2E.app` |

CI (`.github/workflows/ci.yml`) runs them on every pull request. See [docs/TEST_PLAN.md](docs/TEST_PLAN.md) (manual cases per app) and [docs/BUGS.md](docs/BUGS.md) (every bug found and its fix).

## Releasing
The pipeline in `.github/workflows/release.yml` builds, tests, packages and publishes a release:

```bash
echo 0.3.1 > VERSION            # bump
git commit -am "Release 0.3.1" && git tag v0.3.1
git push origin main v0.3.1     # the tag starts the pipeline
```

A few minutes later **HacKey-0.3.1.dmg**, **.zip** and **SHA256SUMS** appear on the Releases page, with the install notes from `docs/RELEASE_NOTES.md`. Run it by hand from the Actions tab to only build and download the files as an artifact.

Not done yet: Developer ID signing and notarization (needs a paid Apple Developer account; once you have one, sign in `package.sh` and add `notarytool` to the workflow, which also removes the right-click-Open step and the re-grant on update).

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

## References
Inspired by [Shortcat](https://shortcat.app), [Vimium](https://github.com/philc/vimium), [vimac](https://github.com/nchudleigh/vimac) and [Homerow](https://www.homerow.app).

## License
No license file yet: add one (for example MIT) before inviting contributions.
