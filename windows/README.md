# HacKey for Windows

Click and scroll with the keyboard, on Windows 10 (1903+) and 11. A separate app from the
Mac one in this repository, with the same behaviour. [SPEC.md](SPEC.md) lists what is the
same, what differs and how each point is tested.

## Install

Download `HacKey-windows` from the newest green run of the **Windows** workflow (Actions tab, on this
branch; GitHub asks you to be signed in), and unzip it.

| File | Opening it |
|---|---|
| `HacKey-Setup.exe` | Asks "Install HacKey for your account?", installs, starts and opens its panel |
| `HacKey.exe` | Runs from where it is; **Install on this PC** in the panel installs it later |

The files are not code-signed. On a downloaded copy Windows asks first: **More info → Run anyway**
(SmartScreen), or **Run**. No administrator rights, no permissions to grant, no firewall rule, nothing
else to install. Remove it from Windows Settings → Installed apps; your settings are kept.

Then press **Ctrl+Shift+K**. Settings are on the HacKey icon next to the clock.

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

## Run as administrator

Off by default, and only for administrator accounts. It is needed to click in windows that run as
administrator. Windows asks you to confirm each time.

**Open at login** always starts HacKey without administrator rights. To get them after signing in, quit
HacKey and open it again. HacKey lives in a folder your own programs can write to, so starting it elevated
without asking would hand administrator rights to any of them.
