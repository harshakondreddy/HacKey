# Contributing to HacKey

Thanks for taking a look. Bug reports, app-compatibility reports and small pull requests are welcome.

## Reporting a problem
Open an [issue](https://github.com/harshakondreddy/HacKey/issues/new/choose). The most useful reports include the macOS version, HacKey version, the app you were in, what you pressed and what you expected. HacKey writes a line per key and scan to its console when started from a terminal (`swift run`); paste the relevant lines if you can, after removing anything private.

## Setting up
Needs macOS 13+ and the Xcode command line tools (Swift 6). No other dependencies.

```bash
git clone https://github.com/harshakondreddy/HacKey.git
cd HacKey
swift build
swift test            # unit tests for the keyboard logic, settings and matching
scripts/build-app.sh  # build/HacKey.app
```

See the README's *Set up from scratch* section for signing and permissions.

## How the code is organised
- `Sources/HackeyCore`: pure logic with no AppKit (the `Session` state machine, settings, fuzzy matching, labels). Every behaviour change here needs a test in `Tests/HackeyCoreTests`.
- `Sources/Hackey`: the app (Accessibility scanner, event tap, overlay, settings panel).
- `Sources/HackeyE2E`: a fixture window for the end-to-end scripts in `scripts/`.

## Pull requests
- Keep them small and focused; explain the problem and how you checked the fix.
- Run `swift test` first. If you change behaviour in a real app, say which app and macOS version you tried.
- Match the surrounding style. Comments explain *why*, not what.
- Do not add dependencies, telemetry or network access beyond the update check; HacKey's privacy promise is part of the product.

See [docs/HANDOFF.md](docs/HANDOFF.md) for new-machine setup, releasing, decisions and open items.

By taking part you agree to follow the [Code of Conduct](CODE_OF_CONDUCT.md).
