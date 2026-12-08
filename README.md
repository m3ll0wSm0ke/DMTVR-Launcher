# D.M.TVR Launcher

The official Windows launcher for **D.M.TVR** by m3ll0w: it installs the game, keeps it up to date from GitHub Releases, verifies and repairs the files, and updates itself.

![Launcher](docs/screenshots/main.png)

## Status

In development, milestone by milestone. What works **today** (Milestone 2):

- Custom dark interface (no stock Windows controls), resizable borderless window.
- Finds an existing D.M.TVR build: **Locate game** points the launcher at a folder that holds `DMTVR.exe`.
- **Play** in VR or **flat screen** (the same `-flat` / `-logFile` arguments as the game's own shortcuts), extra launch arguments.
- Knows when the game is running (**Playing**), and never offers a button that doesn't work yet.
- Settings saved per user; a damaged settings file is kept aside and replaced by defaults.
- Logs in `%LOCALAPPDATA%\D.M.TVR Launcher\logs`.

Coming next: release discovery (M3), download + install (M4), updates, resume and rollback (M5), verify and repair (M6), launcher self-update (M7), publishing automation (M8), security hardening and full end-to-end tests (M9), packaging (M10).

## Building

Requires the .NET 10 SDK.

```
dotnet build
dotnet test
dotnet publish src/DMTVR.Launcher.App -c Release -o publish
```

`publish/DMTVR Launcher.exe` is self-contained: players don't need .NET installed. It is not code-signed yet, so Windows SmartScreen shows "Windows protected your PC" the first time (More info, then Run anyway).

## Layout

| Project | Purpose |
|---|---|
| `src/DMTVR.Launcher.Core` | Versions (SemVer), configuration, settings, install detection, path safety, game launching, button state logic. No UI. |
| `src/DMTVR.Launcher.App` | WPF app (MVVM). `launcher.config.json` holds every repository name and link. |
| `tests/DMTVR.Launcher.Tests` | xUnit tests. |

## Configuration

`src/DMTVR.Launcher.App/launcher.config.json`: game name, executable, the release repositories per channel (`stable` = public `DMTVR-Releases`, `playtest` = private, sign-in required), and the GitHub / Discord / website links. A link left `null` is not shown.

## Security

No tokens or credentials are ever stored in this repository or in the launcher. The launcher never asks for administrator rights.
