# Work notes (so a lost context loses nothing)

Task from Harsha, 2026-12-29 22:00 UTC, loop until 12:00 UTC 2026-12-30 (7 AM ET, extended), no check-ins:
1. windows/PARITY.md: every Mac feature, setting, shortcut, edge case and behaviour (sources, docs,
   history, release notes, earlier HacKey chats), each row with proof. Build anything missing.
2. Windows-native expectations: tray, start with Windows, Win-key conflicts, Explorer/taskbar/Start/
   UWP/Electron, per-monitor DPI, high contrast/dark, installer/uninstaller.
3. Combinations: apps x layouts x DPI x monitors x theme x settings; rapid triggers, overlap, empty and
   huge UIs. Review screenshots and fix small things too.
4. Keep looping build/test/fix on x64 and ARM. Branch claude/magical-noether-ib01pa, draft PR #4,
   nothing into main, free tools only.
5. Final report: parity (closed/left), bugs found and fixed, CI state, what needs a real PC.
Added later: try every setting and shortcut change; end with a green pipeline that uploads a working exe and
setup (artifact HacKey-windows); test a first install on a clean runner and record every prompt.
Hatch (other repo) has its own "Hatch Windows port" session: not ours.

## How to run
CI: .github/workflows/windows.yml on push. Logs: `gh api repos/harshakondreddy/HacKey/actions/jobs/<id>/logs`
(screenshots are base64 between SHOT-BEGIN/SHOT-END; strip U+FEFF). Artifact zips are blocked here.
Local: dotnet build windows/App, windows/e2e; dotnet test windows/tests.

## State at 10:05 UTC 2026-12-30
Green at 2910d18: 18/18 jobs in both runs. Since 08:20: tree badges; late foreground notices; click path read
held keys off-thread; cold first scan.
Open, needs the owner's decision: with "Run as administrator" + "Open at login", the elevated task runs an
exe in a user-writable folder (README, "Run as administrator"). Options: leave and warn; drop elevated
start at login; install the elevated copy under Program Files.
Seen once, not explained: a Shift key-down missing while a shortcut was recorded (Server 2025, d4c9c89);
the test now says what was recorded.
