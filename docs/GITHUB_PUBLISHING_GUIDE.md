# GitHub publishing guide

How GitHub is set up for D.M.TVR distribution, and what the automation may and may not do. Step-by-step publishing
is in RELEASE_PUBLISHING_GUIDE.md.

## Repositories

| Repo | Visibility | Holds |
|---|---|---|
| `DMTVRPROJECT` | private | the Unity game source (never distributed through the launcher) |
| `DMTVR-Playtest` | private | playtest releases only |
| `DMTVR-Releases` | public | stable releases only (empty until the owner picks a first public build) |
| `DMTVR-Launcher` | public | launcher source, CI, launcher releases |
| `DMTVR-LauncherTest` | private | throwaway synthetic releases for the launcher's end-to-end tests (recreated by every test run; never the game) |

## Release asset layout

Game release `vX.Y.Z`: `dmtvr-manifest.json`, `dmtvr-manifest.json.sig`, `win64-pack-000.zip` ... Notes = the
release description (New features / Improvements / Fixes / Known issues). Playtest = pre-release.

Launcher release `vX.Y.Z`: `DMTVR-Launcher.exe`, `launcher-manifest.json`, `launcher-manifest.json.sig`.

## GitHub Actions

- `ci.yml` (launcher repo): build + unit tests on every push. Free (public repo).
- `release-launcher.yml` (launcher repo): on a `v*` tag, tests, builds, signs and publishes the launcher. Runs in the
  `release` environment and needs `MANIFEST_SIGNING_KEY` (secret) + `MANIFEST_KEY_ID` (variable) there.
  **Not set up yet: needs the owner's approval.** Recommended: environment `release` with the owner as required
  reviewer and only tags `v*` allowed to deploy, so nothing can use the key without the owner clicking Approve.
- The game is published from the PC (`tools/publish_release.sh`), using the owner's own `gh` login. Credentials
  are never stored in the Unity project, the launcher source or any build.

## Credentials

| Credential | Lives | Never |
|---|---|---|
| Manifest signing key (private) | publishing PC, outside repos; optionally the protected `release` secret | in a repo, a build, a log, a zip |
| Owner's `gh` login | Windows credential store on the PC | in scripts or files |
| Playtester tokens | each tester's PC, DPAPI-encrypted | anywhere else |
| GitHub App client ID | `launcher.config.json` | (it's public by design, not a secret) |
