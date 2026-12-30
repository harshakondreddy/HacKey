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

## State at 10:55 UTC 2026-12-30
Green at f5a9dd2: 18/18 jobs in both runs, including 20 Alt-held picks and 40 Alt-held scrolls in a row on
each OS. Since 10:05: routine hook reinstall no longer starved by constant input; a setting that cannot be
saved is said on screen.
Decided by the owner, 14:35 UTC: no elevated start at sign-in (done).
Known limit (seen on Server 2025 and Windows 11 ARM runners): the keyboard hook shares HacKey's UI thread. When
that thread stalls (1.6 s after an Alt press in the panel while recording), Windows passes the next keys by and
a shortcut records without them. Fix: run the hooks on their own thread. Why the Alt press stalls is unknown.
Flaky on the ARM runner: Explorer can time out when read ("Operation timed out"), leaving its window unlabelled.
Not covered: a real PC (physical keyboard and mouse, lock and sleep, UAC, mixed DPI, Office/Teams,
Start and notification flyouts, Windows 10/11 x64 desktop).
