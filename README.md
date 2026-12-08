# D.M.TVR Launcher

The official Windows launcher for **D.M.TVR** by m3ll0w: it installs the game, keeps it up to date from GitHub Releases, verifies and repairs the files, and updates itself.

![Launcher](docs/screenshots/main.png)

![Installing a playtest build](docs/screenshots/installing.png)

## Status

In development, milestone by milestone. What works **today** (Milestone 4):

- Custom dark interface (no stock Windows controls), resizable borderless window.
- **Install** the newest build straight from GitHub: shows download size, size on disk and free space, lets you pick
  the folder, then downloads, checks and installs it with real progress (speed, time left, Cancel).
  Every file is checked against a signed list before it's installed; no administrator rights needed.
- Release discovery: the latest release on your channel with its notes. Friends-only **playtest** builds after
  signing in with GitHub (device sign-in; nothing is stored but your own token, encrypted for your Windows account).
- Finds an existing D.M.TVR build: **Locate game** points the launcher at a folder that holds `DMTVR.exe`.
- **Play** in VR or **flat screen**, extra launch arguments, knows when the game is running.
- Settings saved per user; logs in `%LOCALAPPDATA%\D.M.TVR Launcher\logs`.

- **Updates** download only the packages whose files changed (a one-file fix is one ~80 MB package, not the whole
  game), are applied in one checked step that survives a crash or power cut, and keep the previous version so
  **Roll back** (Settings) puts it back. Player files (saves, logs, anything you added) are never touched.
- A paused or interrupted download **resumes** where it stopped, even after closing the launcher or restarting the PC.
- "Play without updating" stays available when an update is waiting.

- **Verify files** (Settings) checks every game file against the signed release; **Repair** then downloads only the
  damaged or missing ones. A build you unzipped yourself is checked against the newest release and, once every file
  matches (or is repaired), the launcher manages it like its own install.

- The launcher **updates itself** from its own GitHub releases (signed and checked, no admin rights).

Coming next: verify and repair (M6), launcher self-update (M7), publishing automation (M8), security hardening and full end-to-end tests (M9), packaging (M10).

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
