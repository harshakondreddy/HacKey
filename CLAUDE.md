# Agent instructions

## Verify locally, don't wait for CI
- Check changes with `swift build && swift test`. This is the gate for committing.
- After pushing, do not poll or sleep waiting for GitHub Actions. macOS runners can
  stay queued for many minutes. Report that CI is pending and carry on or finish.
- Look at CI only when asked, or once at the start of follow-up work.

## Keep builds short
- Never delete `.build/` to "start clean" unless the build is broken because of it.
- Run `scripts/e2e-app.sh` only when input, scanning or overlay code changed. It sends
  real keystrokes and needs a permission grant, so tell the user first.
- Run `scripts/package.sh` only when making a release.
