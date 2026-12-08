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
