# HacKey for Windows

Click and scroll with the keyboard, on Windows 10 (1903+) and 11. A separate app from the
Mac one in this repository, with the same behaviour. [SPEC.md](SPEC.md) lists what is the
same, what differs and how each point is tested.

## Install

1. Unzip `HacKey-Windows-<version>.zip` and put `HacKey.exe` in a folder you can write to.
2. Run it. It is not code-signed, so SmartScreen asks once: **More info → Run anyway**.
3. Press **Ctrl+Shift+K**. Settings are on the HacKey icon in the notification area.

Nothing else to install and no permission to grant.

Or install it for your user (Start menu entry, listed under Installed apps, no administrator rights):
**Install on this PC** in the panel, or `HacKey.exe --install`. Remove it from Windows Settings; your
settings are kept.

## Keys

| Keys | Does |
|---|---|
| Ctrl+Shift+K (or Ctrl+Alt+K) | Show or hide the labels |
| Type a name, then Enter | Click it |
| Shift+Enter / Ctrl+Enter | Right-click / Ctrl-click |
| Alt+label letters | Click that label |
| Tab / Shift+Tab | Move the highlight |
| Esc | Leave |

## Build and test

Needs the .NET SDK. On Windows:

```powershell
dotnet test windows/tests
dotnet build windows/App -c Release
dotnet build windows/e2e -c Release
.\windows\e2e\bin\Release\net48\HacKeyE2E.exe windows\App\bin\Release\net48\HacKey.exe e2e-out
```

The end-to-end tests type and click for real: run them on a machine you are not using.
