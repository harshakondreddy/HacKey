# Security

HacKey runs with the macOS Accessibility permission, which lets it read other apps' interface elements and send clicks and key presses. Security reports are taken seriously.

## Reporting a vulnerability
Please do **not** open a public issue. Use GitHub's private reporting: **Security → Report a vulnerability** on this repository. Include what you found, how to reproduce it and the macOS and HacKey versions. You will get a reply within a few days.

## What HacKey does and does not do
- No telemetry or crash reporting. The network is used only by Check for Updates (GitHub).
- It writes one file, `~/Library/Application Support/Hackey/settings.json`.
- It reads interface element names and positions of the frontmost app only while a mode is active, and keeps them in memory.
- The optional Caps Lock remap runs macOS's own `hidutil` and is undone on quit.

Release builds are ad-hoc signed and not notarized. Verify downloads against `SHA256SUMS` on the release page, or build from source.
