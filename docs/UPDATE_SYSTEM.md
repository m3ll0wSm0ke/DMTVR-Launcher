# Update system

Status: release discovery is implemented (Milestone 3). Downloading, installing, updating and repair follow in Milestones 4-6; this document grows with them.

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
- Installable releases carry `dmtvr-manifest.json` (+ `dmtvr-manifest.json.sig`) and the Windows packages `win64-pack-000.zip`, `win64-pack-001.zip`, ... (each under GitHub's 2 GiB per-file limit). The manifest format is specified in Milestone 4.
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
verifies them, and swaps them in under the same journal as updates (`.dmtvrepair\`, kind `repair`). The previous
version kept for rollback is not touched. If that release is gone from GitHub but a newer one exists, the damaged
files are fixed by updating to it instead.

**Adopt.** A build with no launcher records (unzipped by hand) is checked against the newest release on the channel.
If every file matches, the launcher writes its records and manages it from then on; if some differ, Repair replaces
just those and adopts it.

