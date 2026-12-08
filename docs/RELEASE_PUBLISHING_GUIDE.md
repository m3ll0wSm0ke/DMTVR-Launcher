# Release publishing guide (owner)

Two separate things get published: **the game** (to the playtest or stable releases repo) and **the launcher** (to
DMTVR-Launcher). Each has its own script; both refuse to publish anything incomplete.

## Channels

| Launcher channel | Repo | GitHub release type | Who sees it |
|---|---|---|---|
| **Stable** (default) | `DMTVR-Releases` (public) | normal release | everyone, no sign-in |
| **Playtest** (the "beta" channel, opt-in) | `DMTVR-Playtest` (private) | pre-release | invited friends, after signing in |

Stable is the default for every player. Playtest is only offered after the player signs in **and** picks it in
Settings, so a stable player is never given a beta build, automatically or otherwise.

## Publish a new game version

1. Build the game as usual into `Builds/<name>` and play/smoke-test it. Release builds only when the owner says so.
2. Write the notes from `docs/release-notes/GAME_TEMPLATE.md` (New features / Improvements / Fixes / Known issues).
3. Run (Git Bash, from the Launcher folder):

   ```
   tools/publish_release.sh --build "../Project D.M.T VR/Builds/<name>" --version 0.10.0 \
     --channel playtest --title "D.M.TVR 0.10.0 (<name>)" --notes notes.md
   ```

   For the public channel use `--channel stable --confirm-tested` (stable is never published untested).

The script refuses when: the build is incomplete (no `DMTVR.exe`, `UnityPlayer.dll` or `DMTVR_Data`); the version
isn't newer than the newest release on that repo; the tag exists; a pack is over GitHub's 2 GiB limit or there are
too many; the storage budget would be passed (STORAGE_USAGE_AND_LIMITS.md); the manifest lists saves, logs, caches or
the dev key. Otherwise it packs and signs the build, creates the release with every pack, shows the uploaded assets
and (playtest) syncs tester access. Launchers see the new version on their next check.

**Artwork:** add `--background art.jpg` (JPEG, at most 8 MB, 16:9 looks best) and the launcher uses it as its
background while that's the newest release on the channel. Without it, the built-in art is shown. Release notes are
the news/announcement text the launcher shows next to the button.

Versions: `0.<milestone>.<build>`, SemVer. A playtest-only build may use a suffix, e.g. `0.10.0-playtest.2`.

## Publish a new launcher version

1. Bump `<Version>` in `Directory.Build.props`.
2. Write `docs/release-notes/launcher-<version>.md`.
3. Commit and push, then run `tools/publish_launcher.sh`. It requires a clean, pushed tree and passing tests, builds
   the single-file exe, signs the launcher manifest and creates release `v<version>` on DMTVR-Launcher with
   `DMTVR-Launcher.exe`, `launcher-manifest.json` and its signature. Installed launchers update themselves from it.

**Or from GitHub Actions** (`.github/workflows/release-launcher.yml`): pushing a tag `v<version>` runs the same steps
on GitHub's free runners for this public repo. It needs the signing key as the `MANIFEST_SIGNING_KEY` secret (and
`MANIFEST_KEY_ID` variable) of an environment named `release`, ideally with the owner as required reviewer. **That
secret has not been added; it needs the owner's approval.** Without it the workflow stops before signing and
publishes nothing. If the release already exists (published from the PC) the workflow skips.

## Why the game isn't built on GitHub Actions

Unity needs a licensed editor on the runner, the project's Library takes a long rebuild, and checking out its LFS
files every run would use up the free Git LFS bandwidth (metered, so a cost risk). A self-hosted runner on this PC
would be free, but on the public launcher repo any pull request could run code on the PC, and the protection rules
that would make it safe on the private repo need a paid plan. So game publishing stays a one-command script on the
PC, and only the small launcher is built in the cloud.

## Removing a release

`gh release delete v<version> --repo m3ll0wSm0ke/<repo> --cleanup-tag`. Keep the newest and the one before it
(players roll back to the previous version locally, but a fresh install can only get what's published).


## Game builds on the game repo (2026-12-09, launcher 1.0.2 and later)

The launcher now installs the latest release of `m3ll0wSm0ke/DMTVRPROJECT` (see UPDATE_SYSTEM.md). For every game build release:

1. Make the game's release as usual (tag = build name, `DMTVR-latest.zip` + `DMTVR-Quest.apk`; keep only the latest).
2. `tools/attach_to_game_release.sh --build "E:/Unity Project D.M.TVR/Project D.M.T VR/Builds/<name>" --tag <name>`. The version defaults to the next minor after `tools/game-version.txt`.
3. Commit `tools/game-version.txt`.

Installed launchers see the new build on their next start. `publish_release.sh` (DMTVR-Releases / DMTVR-Playtest) is kept for a later public channel.
