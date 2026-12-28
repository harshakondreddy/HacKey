# Handoff

What a new machine, or a new developer, needs to carry on. Behaviour is in [FEATURES.md](FEATURES.md), fixed bugs in [BUGS.md](BUGS.md), test cases in [TEST_PLAN.md](TEST_PLAN.md).

## New Mac setup
```bash
git clone https://github.com/harshakondreddy/HacKey.git
cd HacKey
swift test
scripts/build-app.sh   # build/HacKey.app
```
- macOS 13+ and Xcode command line tools (Swift 6). `gh` (`brew install gh`, `gh auth login`) for releases.
- Grant Accessibility to the built app.
- **Local signing:** create a Code Signing certificate named `HacKey Local Signing` (Keychain Access > Certificate Assistant), or the grant is lost on every rebuild.
- **Release signing:** `scripts/setup-signing.sh` stores the `SIGNING_P12` and `SIGNING_P12_PASSWORD` repository secrets. Run it once in the project's life. If the secrets exist, do not replace them. Keep the `.p12` backup and password in a password manager.
- Settings live in `~/Library/Application Support/Hackey/settings.json`. Copy it to keep your shortcuts.

Never commit certificates, passwords or a personal settings file.

## Releasing
1. Run `swift test`. There is no CI workflow (owner's choice); the release runs the unit tests.
2. Commit straight to `main`, set `VERSION`, `CHANGELOG.md` and `docs/RELEASE_NOTES.md`.
3. `git tag vX.Y.Z && git push origin vX.Y.Z`. The Release workflow publishes it.

Without the signing secrets the release is ad-hoc signed, and users lose the Accessibility grant when they update. The release uses `macos-26-intel`, because the arm64 runner has had capacity shortages; the release is built for both chips (`HACKEY_ARCHS`).

## Decisions and why
| Decision | Reason |
|---|---|
| Self-signed certificate, no notarization | No paid Apple Developer ID. The stable signature is what keeps the permission across updates. |
| Updater checks SHA-256, code signature and signing identity | Only a build from the same certificate may replace the app. |
| Overlay is a non-activating panel that joins all Spaces and full-screen apps | Labels were appearing on the desktop Space instead of over full-screen apps. |
| Panel has an opaque background | A light wallpaper washed it out. |
| Accessibility scans run on one serial queue; superseded scans are skipped | Rapid shortcut presses left a long backlog. |
| Shortcuts allow up to 3 ordinary keys plus modifiers | A multi-key shortcut also swallows its first keys. |
| Scroll mode is off; Scroll while typing replaces it | Owner's choice. `"scrollModeEnabled": true` brings it back. |

## Testing
- Unit tests run on Linux too: `docker run --rm -v "$PWD":/src -w /src swift:6.3 swift test --scratch-path /tmp/build`
- `Tests/stress/run.sh` needs Accessibility and Screen Recording. It prints screenshots into the log as base64 between `SHOT-BEGIN` and `SHOT-END`, and creates a virtual second display.
- An automated Mac cannot test full-screen Chrome or a context menu longer than its window. Check both on a real Mac.
- After granting permissions by script, restart `tccd` or the grant is not picked up.

## Open items
- [ ] Confirm labels appear over full-screen Chrome on a new tab.
- [ ] Confirm the signing secrets are set, and that an update keeps the Accessibility grant on a real Mac.
- [ ] Caps Lock turning the letter arrow keys on and off (requested; not built when this was written).
- [ ] Dvorak and Colemak: shortcuts display the QWERTY letter.
- [ ] Never verified: Caps Lock as Option, Open at login, a physical second monitor, Notion and VS Code.
