# Launcher architecture

C# / .NET 10, WPF with MVVM (CommunityToolkit.Mvvm), published as one self-contained `win-x64` exe (no .NET install
needed, ~65 MB). The source lives in its own repository, separate from the Unity game.

## Projects

| Project | What it holds |
|---|---|
| `src/DMTVR.Launcher.Core` | Everything that isn't UI, and is unit-tested: versions (SemVer), configuration + settings, GitHub release discovery, signed manifests, packs, downloads, install / update / repair / rollback, crash journal, launcher self-update, the launcher's own installer, diagnostics, the button-state logic. |
| `src/DMTVR.Launcher.App` | The WPF app: one window, custom styles (no stock Windows controls), view model split by feature (`MainViewModel.*.cs`), Windows-only services (dialogs, token storage with DPAPI, shortcuts and registry for setup). |
| `src/DMTVR.Launcher.Publisher` | Command-line tool for publishing: `pack` (build folder -> signed manifest + packs), `sign-launcher` (launcher exe -> signed launcher manifest). |
| `tests/DMTVR.Launcher.Tests` | xUnit: unit tests, live GitHub tests and end-to-end tests (see TESTING_REPORT.md). |

## Core modules (namespaces)

| Namespace | Responsibility |
|---|---|
| `Versioning` | `SemVersion` (SemVer 2.0 ordering, pre-releases). |
| `Config` | `launcher.config.json` (repositories per channel, links, trusted public keys; validated), `settings.json` (player settings; sanitized on load, damaged files kept aside), `AppPaths`. |
| `Auth` | GitHub App device-flow sign-in (no client secret). |
| `Releases` | `GitHubReleaseClient` (REST, ETag, rate limits), `ReleaseSelector` (which releases a channel may offer), `ReleaseService` (cache, offline fallback). |
| `Manifest` | `GameManifest` (every file: path, size, SHA-256, pack), `PackBuilder`, `ManifestSignature` (ECDSA P-256). |
| `Install` | `ReleasePackageLoader` (manifest + signature from a release), `FileDownloader` (resumable HTTPS, retries, stall timeout, speed limit), `GameInstaller` (install, update, repair, adopt, rollback, crash recovery), `PendingJobStore`, `PathGuard`. |
| `Game` | `InstallDetector`, `GameLauncher` (start with arguments, running detection). |
| `State` | `PrimaryAction`: one pure function from a snapshot to the main button (Install / Play / Update / Resume / Repair...). |
| `SelfUpdate` | `LauncherUpdater` (signed launcher manifest, download, rename-swap). |
| `Setup` | `LauncherSetup` (per-user install of the launcher, uninstall). |
| `Diagnostics` | File log, diagnostics export. |

## Data flow

```
GitHub release (tag vX.Y.Z)                launcher
  dmtvr-manifest.json  ──signature──►  check against embedded public keys
  dmtvr-manifest.json.sig                  │
  win64-pack-000.zip ...  ──sha256──►  check each pack, extract, check each file
                                           │
                               staging ──one atomic move/swap──► install folder
```

- The installer never sees "GitHub": an `InstallPackage` carries the verified manifest and a function that maps a
  pack to a download source. Another storage provider only needs a different loader (see DISTRIBUTION_ARCHITECTURE.md).
- Every state change on disk goes through a journal (`.dmtvr/journal.json`) whose steps can be re-run, so a crash or
  power cut at any point is finished on the next start.

## Files on the player's PC

| Where | What |
|---|---|
| `%LOCALAPPDATA%\Programs\D.M.TVR Launcher\DMTVR Launcher.exe` | The launcher, once installed (or wherever the player runs it from). |
| `%LOCALAPPDATA%\D.M.TVR Launcher\` | `settings.json`, `logs\`, `cache\` (release lists), `github-signin.bin` (playtesters only, DPAPI-encrypted), `pending-job.json`, `launcher-update\`. |
| Game folder (default `%LOCALAPPDATA%\D.M.TVR\Game`, changeable) | The game, `.dmtvr-manifest.json(.sig)`, `.dmtvr-install.json`, hidden `.dmtvr\` (staging, previous version, journal). `Saves\`, `Logs\` and anything else the player added are never touched. |

No administrator rights are needed anywhere.
