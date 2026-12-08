# Testing report

Last full run: 2026-12-08, Windows 11, .NET 10. **All 172 automated tests pass**, plus the scripted installer test.

| Suite | Tests | How to run | Result |
|---|---|---|---|
| Unit (local HTTP fakes, temp folders) | 153 | `dotnet test` | pass |
| Live GitHub (real API + the real v0.9.0 playtest release, full install, byte-for-byte compare) | 5 | `DMTVR_LIVE_TESTS=1 DMTVR_LIVE_GITHUB_TOKEN=$(gh auth token) DMTVR_LIVE_INSTALL_DIR=<dir> dotnet test` | pass |
| End-to-end (real GitHub releases, real downloads) | 14 | `DMTVR_E2E=1 DMTVR_LIVE_GITHUB_TOKEN=$(gh auth token) dotnet test --filter EndToEndTests` | pass (about 2 minutes) |
| Launcher installer (real install/uninstall on this PC via UI Automation) | 1 script | `powershell -File tools/e2e_launcher_setup.ps1 -Exe <published exe> -HomeDir <test home>` | pass |

CI runs the unit tests on every push (GitHub Actions, `ci.yml`).

## The end-to-end setup

Each run deletes every release in the private test repo `m3ll0wSm0ke/DMTVR-LauncherTest` and publishes fresh ones,
signed with a key created for that run (the launcher trusts only that key during the test):

- `v1.0.0`, `v1.1.0`: a synthetic build (~16 MB in several packs; the "game exe" is a copy of Windows' PING.EXE so
  "game running" is a real process). 1.1.0 changes one file, adds one and removes one.
- Broken pre-releases: `1.2.0-corrupt` (a pack altered after signing, same size), `1.3.0-badhash` (signed list with
  a wrong file checksum), `1.4.0-badsig` (signed with another key), `1.5.0-missing` (one pack never uploaded).
- `9.9.9-launcher`: a signed launcher release.

## The 19 required cases

| # | Case | Test | Verified |
|---|---|---|---|
| 1 | Fresh launcher installation | `tools/e2e_launcher_setup.ps1` | Real published exe; INSTALL clicked through UI Automation: exe copied (same size), Start menu + Desktop shortcuts point at it, Apps entry with uninstall command, installed copy starts and doesn't offer to install again; then uninstall through the Apps entry's command removes exe, folder, shortcuts and entry, keeps settings. |
| 2 | First-time game installation | `E02_E03_…`; live `Full_install_of_the_latest_playtest_build_from_github` | Installed folder equals the build byte for byte; player data in the build (`Saves/`) never shipped. Also a real install of the actual v0.9.0 playtest release. |
| 3 | Existing game detection | `E02_E03_…` | Own install detected as Installed; a hand-unzipped copy detected as Unmanaged, verified against the release and adopted. |
| 4 | No update available | `E04_E05_…` | Installed 1.1.0 vs newest stable 1.1.0: nothing offered. |
| 5 | New release available | `E04_E05_…` | Installed 1.0.0: 1.1.0 offered; broken pre-releases never offered to stable; the beta view does see pre-releases. |
| 6 | Successful update | `E06_E17_…` | Only packs with changed files downloaded; result equals 1.1.0 exactly; record says 1.1.0. |
| 7 | Failed download | `E07_…` | Release missing a pack refused before download; GitHub refusing an asset reported, no file left behind. |
| 8 | Interrupted download | `E08_E19_…` | Download stopped at 4 MB (speed-limited to make it deterministic); nothing installed; next session resumed from >= 4 MB with a Range request and finished correctly. |
| 9 | Corrupted archive | `E09_…` | Pack checksum mismatch caught; nothing installed. |
| 10 | Invalid checksum | `E10_…` | "UnityPlayer.dll failed its checksum"; nothing installed. |
| 11 | Invalid signature | `E11_…` | Refused before any pack download. |
| 12 | No internet connection | `E12_…` | Check fails with a clear message; with an earlier answer cached the launcher shows it (stale) with 1.1.0; downloads fail cleanly. |
| 13 | GitHub API rate limiting | unit `Rate_limit_reads_the_reset_time`, `Rate_limit_is_remembered_and_github_is_left_alone_until_reset`; E2E `E13_…` | Real 403/429 rate-limit answers (headers as GitHub sends them) are parsed and GitHub isn't asked again before the reset. Live: a real refused request is reported clearly and real rate-limit headers are present. A real exhausted limit is not forced live (it would block this network for an hour). |
| 14 | Game already running | `E14_…` | Update refused with "Close D.M.TVR first" while the real process runs; files untouched; succeeds once it's closed. |
| 15 | Missing game files | `E15_E16_…` | Deleted exe + damaged data file found; status Damaged. |
| 16 | Repair operation | `E15_E16_…` | Only the bad files re-downloaded; result equals 1.1.0 exactly; status Installed. |
| 17 | Update rollback | `E06_E17_…` | Roll back to 1.0.0 gives exactly 1.0.0, the save file untouched; update again works. |
| 18 | Launcher self-update | `E18_…` | Finds the newer signed launcher, downloads it, replaces a **running** exe; result matches the signed SHA-256; leftovers cleaned. |
| 19 | Restart after interrupted installation | `E08_E19_…`, `E19_…` | Interrupted download resumed by a new session; an update cut off mid-swap (simulated power cut after 3 file moves) is finished by the next start's recovery, result equals 1.1.0 exactly. Unit tests repeat the power cut at every single move for update, rollback and repair. |

## Also covered by unit tests

SemVer ordering; config/settings validation (damaged files kept aside); path safety (traversal, drive letters,
device names, protected folders); manifest validation and signatures (tampered byte, wrong key, unknown key);
download retries, stall timeout, Range resume, speed limit; disk-space checks; pack grouping; update planning;
paused-job validation (can't point at system folders); diagnostics export never containing the sign-in token or
cache; installer/uninstaller behaviour; button-state logic for every state.

## Not automated

- The WPF screens are checked by rendering the real window to PNG at each milestone (`--screenshot`, debug-only
  demo modes drive real installs/updates/repairs through the UI) and reviewing them.
- Real launcher self-update from GitHub: a 0.9.9 Release build, run from a folder, showed "Launcher 1.0.0 available",
  the link was clicked through UI Automation, and it downloaded the published 1.0.0, swapped itself (the exe's
  SHA-256 equals the signed one), restarted with `--updated-from 0.9.9` and left no leftovers. Passed 2026-12-08.
- Steam Deck / Proton isn't available here. The signature check that failed there now has a managed fallback,
  cross-checked against .NET's ECDSA by `P256Tests` (random keys, tampered data/signatures, malformed input).
