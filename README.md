# D.M.TVR Launcher

The official Windows launcher for **D.M.TVR** by m3ll0w. It installs the latest build from the game's GitHub
releases, checks for game and launcher updates every time it opens, verifies and repairs the game, and keeps itself up
to date. Free to run, no administrator rights. The game's builds are private for now: sign in with a GitHub account
that has access.

![Launcher](docs/screenshots/main.png)

**Players:** download `DMTVR-Launcher.exe` from [Releases](https://github.com/m3ll0wSm0ke/DMTVR-Launcher/releases)
and follow the [installation guide](docs/INSTALLATION_GUIDE.md). It isn't code-signed yet, so Windows SmartScreen asks
the first time (More info, Run anyway); see [why](docs/SECURITY_AND_SIGNING.md).

## Features

- **Install** the game: shows download size, size on disk and free space; any folder (no admin); real progress with
  speed and time left; pause, and resume later, even after a restart.
- **Signed and checked**: every release's file list is signed; every pack and file is checked before it's installed.
- **Updates** download only the packages whose files changed and are applied in one crash-safe step; the previous
  version is kept so **Roll back** can put it back. Optional automatic downloads and a download speed limit.
- **Verify files / Repair** re-downloads only damaged or missing files; a hand-unzipped build can be adopted.
- **Play** in VR or flat screen, with extra launch arguments; knows when the game is running.
- **Source**: the newest release of the game repository (signed launcher files attached to each build's release),
  with GitHub sign-in because those builds are private. More channels can be added in `launcher.config.json`.
- **Updates an old, hand-located game folder** to the latest build, downloading only the files that differ.
- **Controller / Steam Deck**: full gamepad navigation, bundled fonts, drawn icons, software rendering under Proton.
- **Self-update** from this repo's signed releases, and a **per-user installer** (Start menu, Apps list, uninstall).
- **Diagnostics**: logs, and a diagnostics zip you save yourself. Nothing is ever sent anywhere.
- Player files (saves, logs, anything you add to the game folder) are never touched.

## Documentation

| | |
|---|---|
| [Installation guide](docs/INSTALLATION_GUIDE.md) | for players |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | common problems |
| [Launcher architecture](docs/LAUNCHER_ARCHITECTURE.md) | projects, modules, files on disk |
| [Update system](docs/UPDATE_SYSTEM.md) | discovery, packages, install, updates, repair, self-update |
| [Security and signing](docs/SECURITY_AND_SIGNING.md) | what protects players; code-signing options and costs |
| [Release publishing guide](docs/RELEASE_PUBLISHING_GUIDE.md) | how to publish a game or launcher version |
| [GitHub publishing guide](docs/GITHUB_PUBLISHING_GUIDE.md) | repos, Actions, credentials |
| [Distribution architecture](docs/DISTRIBUTION_ARCHITECTURE.md) | packs, manifests, provider independence |
| [Free hosting options](docs/FREE_HOSTING_OPTIONS.md) | GitHub, R2, B2, Steam: quotas and costs |
| [Storage usage and limits](docs/STORAGE_USAGE_AND_LIMITS.md) | limits and the storage budget |
| [Private playtesting guide](docs/PRIVATE_PLAYTESTING_GUIDE.md) | inviting testers |
| [Future Steam migration](docs/FUTURE_STEAM_MIGRATION.md) | what carries over |
| [Testing report](docs/TESTING_REPORT.md) | the 19 end-to-end cases and how they're tested |

## Building

Requires the .NET 10 SDK.

```
dotnet build
dotnet test
dotnet publish src/DMTVR.Launcher.App -c Release -o publish
```

`publish/DMTVR Launcher.exe` is self-contained (players don't need .NET).

## Configuration

`src/DMTVR.Launcher.App/launcher.config.json`: game name and exe, release repositories per channel, the GitHub App
client ID for playtest sign-in, trusted manifest public keys, and the GitHub / Discord / website links (a link left
`null` isn't shown).

## Security

No tokens, passwords or private keys are stored in this repository or in the launcher. The launcher never asks for
administrator rights and never changes Windows security settings. Report security problems privately to the owner
through GitHub rather than in a public issue.
