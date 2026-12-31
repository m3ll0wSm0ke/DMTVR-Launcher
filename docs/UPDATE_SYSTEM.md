# Update system

Status: complete (Milestones 3-10): discovery, install, updates, resume, rollback, verify/repair, launcher self-update, download settings.

## Channels

| Channel | Repository | Who | Sign-in |
|---|---|---|---|
| `stable` (default) | `m3ll0wSm0ke/DMTVR-Releases` (public) | everyone | none |
| `playtest` | `m3ll0wSm0ke/DMTVR-Playtest` (private) | friends the owner adds as collaborators | GitHub device flow |

Channels are defined in `launcher.config.json`. The playtest channel only appears once `githubAppClientId` is set.

## What counts as a release

- Published GitHub release (drafts are never offered).
- Tag is a semantic version: `v0.9.0`, `v0.10.0-playtest.1`. Other tags are ignored.
- Pre-releases (flagged, or with a `-suffix` tag) are offered only on non-stable channels.
- The **highest version** wins, not the newest date.
- Installable releases carry `dmtvr-manifest.json` (+ `dmtvr-manifest.json.sig`) and the Windows packages `win64-pack-000.zip`, `win64-pack-001.zip`, ... (each under GitHub's 2 GiB per-file limit). The manifest format is below (Milestone 4).
- Release notes are the release description (Markdown). The launcher shows headings, bullets and paragraphs as plain text; nothing in them is loaded or executed.

## Checking for updates

- On start (if "Check for updates when the launcher opens" is on) and with **Check for updates**.
- Uses the REST API `GET /repos/{owner}/{repo}/releases?per_page=30` with `User-Agent: DMTVR-Launcher/<version>` and `X-GitHub-Api-Version: 2022-11-28`.
- Cached in `%LOCALAPPDATA%\D.M.TVR Launcher\cache\releases-<channel>.json` with the ETag. An automatic check within 10 minutes of the last one uses the cache; every request sends `If-None-Match`, and GitHub answers `304 Not Modified` when nothing changed.
- Unauthenticated limit: 60 requests/hour per IP. On a rate-limit answer the reset time is stored and GitHub is not asked again before it.
- Offline / timeouts / errors: the last known answer is shown with a note; with no cache the launcher says it could not reach GitHub. Nothing crashes, nothing is guessed.

## Sign-in for private channels

- GitHub App device flow: the launcher shows a code, the player approves it on github.com. Only the app's public client ID is in the launcher; no secret.
- The token can read only what the app is installed on (the playtest repository) and what the player can access.
- Tokens last 8 hours and are refreshed automatically (refresh tokens last 6 months; device-flow tokens refresh without a client secret). Stored encrypted with Windows DPAPI for the current Windows user; **Sign out** deletes it.

## Who can see playtest builds

- Everyone with access to the private game source repo (`m3ll0wSm0ke/DMTVRPROJECT`) gets access to `DMTVR-Playtest` automatically: `tools/sync_playtest_access.sh` (add-only) runs on every playtest publish. Owner decision 2026-12-08.
- GitHub sends each person an invitation they must accept once (email or github.com/notifications).
- Friends who should get builds but not the source code: add them to `DMTVR-Playtest` only (repo, Settings, Collaborators). The sync never removes anyone.
- A private repo on a personal account has a single collaborator level (write). A free GitHub organization would allow read-only testers; not needed while testers are trusted.

## Release packages (Milestone 4)

A release the launcher can install carries these assets:

| Asset | What it is |
|---|---|
| `dmtvr-manifest.json` | Every game file: path, size, SHA-256 and which pack holds it, plus each pack's size and SHA-256. |
| `dmtvr-manifest.json.sig` | `{ keyId, signature }`: an ECDSA P-256 / SHA-256 signature over the exact manifest bytes. |
| `win64-pack-NNN.zip` | The game files in packs of about 384 MB (never over 1,900 MB, under GitHub's 2 GB per-file limit). A 50 GB build is about 130 packs; a release holds up to 1,000 assets. |

The launcher has the **public** key in `launcher.config.json` (`manifestKeys`). The private key lives only on the
publisher's machine (`E:\Unity Project D.M.TVR\SigningKeys`) and is never committed, uploaded or shipped.

**Installing** (`GameInstaller`):
1. Download the manifest and signature and verify the signature against a trusted key. Then check the manifest:
   matching game id, release tag equal to its version, safe relative paths only, no duplicate names, nothing inside a
   protected path (`Saves/`, `Logs/`, `DMTVR_Data/UWBCache*`), every pack present on the release with the right size.
2. Refuse a folder that isn't empty, and a drive without room for the download plus the game plus 512 MB.
   Nothing has been downloaded at this point.
3. Download each pack into `<folder>.dmtvr-staging/packs` over HTTPS. A dropped download carries on with an HTTP Range
   request, and a pack that was already downloaded and verified is reused. Each pack is checked by SHA-256 before use.
   Private (playtest) packs come through the GitHub API with the player's own sign-in token.
4. Unpack only the files the manifest lists. Any other zip entry, or any path that escapes the folder, stops the
   install. Each unpacked file is checked by size and SHA-256.
5. Write `.dmtvr-install.json` (plus a copy of the manifest and signature), then move the finished folder into place in
   one step. A failed or cancelled install never leaves a half-installed game.

**Publishing**: `tools/publish_release.sh --build <dir> --version X.Y.Z --channel playtest|stable --title ... --notes notes.md`
packs and signs the build, refuses a manifest that lists private files, creates the GitHub Release (playtest = a
pre-release on the private repo) and syncs playtest access. `Saves/`, `Logs/`, UWB caches, Burst debug info and
anything named `DevKey*` are never packed.

## Updates, resume and rollback (Milestone 5)

**Update plan.** The installed game keeps its signed manifest (`.dmtvr-manifest.json` + `.sig`). A file is kept when
the new manifest has it with the same SHA-256 and size and the file on disk has that size; every other listed file is
fetched, and files the new version no longer lists are removed. Only the packs holding fetched files are downloaded.
If the installed manifest is missing or doesn't verify, everything is fetched again (still one verified step).

**Working folder.** Updates work inside the hidden `<install folder>\.dmtvr\`: `staging\<version>\` (packs,
done-markers, the verified incoming files), `previous\` (the files the last update replaced, for rollback) and
`journal.json`. Everything is on the install drive, so every move is a rename.

**Applying (journal).** Before the first game file moves, the list of files to replace and remove is written to
`journal.json`. Each step can be repeated safely (a file still in staging hasn't been placed; a file already in
`previous\` was moved aside), so after a crash or power cut the next launcher start finishes the job. The game must be
closed: if it's running, the update waits, already downloaded. Tested by cutting power after every single file move.

**Resume.** Each started install/update is saved in `%LOCALAPPDATA%\D.M.TVR Launcher\pending-job.json`. Finished packs
are marked done; a half-downloaded pack continues with an HTTP Range request. If a newer release appears meanwhile,
the old work is discarded and the new version is fetched instead.

**Rollback.** Settings shows "Roll back" when `previous\` holds a complete, signature-checked copy of every file that
differs from the version before. Rolling back uses the same journal. Only one step back is kept.

## Verify, repair and adopt (Milestone 6)

**Verify** reads every file the installed (signature-checked) manifest lists and compares size and SHA-256. It only
reads; files the manifest doesn't list (saves, logs, things the player added) are ignored.

**Repair** downloads only the packs that hold damaged or missing files, from the release of the installed version,
verifies them, and swaps them in under the same journal as updates (`.dmtvr
epair\`, kind `repair`). The previous
version kept for rollback is not touched. If that release is gone from GitHub but a newer one exists, the damaged
files are fixed by updating to it instead.

**Adopt.** A build with no launcher records (unzipped by hand) is checked against the newest release on the channel.
If every file matches, the launcher writes its records and manages it from then on; if some differ, Repair replaces
just those and adopts it.

## Launcher self-update (Milestone 7)

Launcher releases live on the public `m3ll0wSm0ke/DMTVR-Launcher` repo, tagged `vX.Y.Z`, with three assets:
`DMTVR-Launcher.exe`, `launcher-manifest.json` (`{schema, product: "dmtvr-launcher", version, file, size, sha256}`)
and `launcher-manifest.json.sig` (same key and format as game manifests).

When it checks for game updates, the launcher also checks its own repo (cached the same way). A newer version is
offered only if the manifest's signature verifies, its version equals the release tag, and the exe's size on GitHub
matches. "Update" in the footer downloads the exe into `%LOCALAPPDATA%\D.M.TVR Launcher\launcher-update\`
(resumable) and checks its SHA-256. Then the running launcher renames itself to `DMTVR Launcher.exe.old` (Windows
allows renaming a running program), the new exe takes its name, and the new launcher is started with
`--updated-from <old version>`. It deletes the `.old` file on start. If the new one can't start, the old one is put back.
If the folder doesn't allow the swap, the launcher never asks for administrator rights: it links to the release page.

Publishing: bump `<Version>` in `Directory.Build.props`, commit and push, then
`tools/publish_launcher.sh --notes notes.md`. It runs the tests, builds the single-file exe, signs the manifest
(`Publisher sign-launcher`, which reads the version from the exe itself) and creates the release.
The launcher exe isn't Authenticode-signed yet, so Windows SmartScreen may warn on the first download
("More info" > "Run anyway"); see the README.


## Download settings (Milestone 8)

- **Download updates automatically** (Settings, off by default): after a check finds a newer version on the player's
  channel, or a paused update exists, the launcher starts or resumes it by itself, but only while the game is closed.
  The update is still applied in one checked step and the previous version is kept for rollback. It never switches
  channel: a stable player is never given a playtest/beta build (that needs the player to pick the channel, and a
  GitHub sign-in).
- **Download speed**: No limit (default), or 1 / 2 / 5 / 10 / 25 / 50 / 100 MB/s. The limit is read on every chunk, so
  changing it applies to a download that is already running.

## How the launcher replaces itself (design note)

The Milestone 1 plan had a separate small updater exe. The final design needs none: Windows lets a running exe be
renamed (not overwritten), so the launcher stages the verified new exe beside itself (`.new`), renames itself to
`.old`, renames `.new` into place and starts it with `--updated-from <old version>`. If the new one can't start, the
old one is put back. Leftovers are removed on the next start. In a folder the launcher can't write to, it never asks
for administrator rights; it links to the release page instead.


## Source of the game: the game repo's latest release (2026-12-09, launcher 1.0.2)

The owner asked for the launcher to always use the latest release of `m3ll0wSm0ke/DMTVRPROJECT` and to check for game and launcher updates on every start.

- `launcher.config.json` has one channel, `stable` = `m3ll0wSm0ke/DMTVRPROJECT`, `requiresSignIn: true` (the repo is private; players sign in with GitHub, and the "D.M.TVR Launcher" GitHub App must be installed on that repo). There is no channel picker while only one channel exists.
- That repo tags releases by build name (`open-neighbourhood`), not by version. A release is installable when it carries the signed manifest, the packs and exactly one `dmtvr-version-X.Y.Z.txt`. The version comes from that file name and must equal the signed manifest's version (`ReleasePackageLoader` refuses a mismatch), so the marker can't be used to fake a version. A SemVer tag still wins over a marker.
- Every start runs a forced check (game releases, then the launcher's own releases); ETags keep an unchanged check cheap. The "Check for updates when the launcher opens" switch was removed.
- A hand-added (Unmanaged) folder plus an installable release shows DOWNLOAD UPDATE: it runs verify-and-repair against the latest manifest, replacing only the differing files, and then the folder is managed (with auto-download on, this happens by itself).
- Publishing: after the normal game release exists (zip + APK), run `tools/attach_to_game_release.sh --build "<Builds/name>" --tag <tag>`; it signs, packs and uploads the launcher files to that release and records the version in `tools/game-version.txt` (commit it).

## Playtest channel: D.M.TVR 2.0 pre-releases (2026-12-31, launcher 1.0.5)

- `playtest` = the same private repo, `includePreReleases: true`. Stable ignores pre-releases, so nobody is moved to 2.0 without choosing it.
- Playtest builds have their own folder (`PlaytestDirectory` in settings.json, default "<default folder> Playtest"). The two channels never share a folder.
- An Unreal build is two programs: `Headset/DMTVR.exe` and `Flat/DMTVRFlat.exe`. VR / FLAT SCREEN picks one (`GameLauncher.ExecutableFor`). Their `Saved` folders (settings, browser sign-ins) are protected.
- Publishing: `tools/publish_unreal_prerelease.sh --build <folder> --version 2.0.0-pre.N --notes notes.md [--dry]`. It uploads to a draft first and never touches the stable release.

Since 1.0.6: the first time a playtest build is newer than the stable one, the launcher switches to PLAYTEST by itself (`PlaytestShown`), the switch is on the main screen, and the launcher installs its own updates when it opens (unless "Download updates automatically" is off). A pre-release also gets ONE ready-to-play zip (`--zip`).
