# Distribution architecture

**Goal:** get D.M.TVR to friends throughout development, and later to everyone, at zero cost, with no file-size
ceiling and no launcher rebuild when the game grows.

## Today: everything on GitHub (free)

| What | Where |
|---|---|
| Game source | private repo (unchanged) |
| Stable builds (public) | `m3ll0wSm0ke/DMTVR-Releases`, kept empty until the owner picks a first public build |
| Playtest builds (friends) | `m3ll0wSm0ke/DMTVR-Playtest` (private, releases only, no source) |
| Launcher source + releases | `m3ll0wSm0ke/DMTVR-Launcher` (public) |
| Tags, notes, manifests, channel metadata | the GitHub releases themselves |

GitHub manages versions (tags `vX.Y.Z`), patch notes (release description), release manifests (signed assets),
stable vs beta (normal release vs pre-release in a separate repo) and publishing (scripts + the launcher workflow).

## Big builds: packs + a file-level manifest

The launcher never needs one asset to hold the whole game:

- The build folder is split into **packs** (`win64-pack-NNN.zip`, each under 1.9 GiB; GitHub's per-file limit is
  2 GiB). Files are grouped by folder so an update usually touches few packs.
- The signed **manifest** lists every file (path, size, SHA-256, which pack) and every pack (size, SHA-256).
- A release can hold 1000 assets (the publish script stops at 900): 900 x 1.9 GiB is about 1.7 TB, far past the
  50 GB planning target.
- Downloads resume (HTTP Range, kept across restarts); every pack and file is verified; extraction is checked;
  install is atomic; updates fetch only packs with changed files; the previous version is kept for rollback.

## Provider independence

The manifest format is the same whatever stores the bytes. In code, the installer receives an `InstallPackage`:
the verified manifest plus a function `pack -> download source` (URL + optional token). It knows nothing about
GitHub. Today `ReleasePackageLoader` builds that function from a GitHub release's assets.

To add another store (Cloudflare R2, any S3-compatible bucket, an HTTPS mirror):

1. Publish the same packs there and the same signed manifest (the signature protects the bytes wherever they're stored).
2. Add a loader that maps pack names to that store's URLs (for private buckets: short-lived presigned URLs handed out
   per player, never a permanent key in the launcher), and add the host to the HTTPS allow-list.
3. Select it per channel in `launcher.config.json`.

No change is needed in download, verify, install, update, repair or rollback code. Nothing like this is set up now:
see FREE_HOSTING_OPTIONS.md for why GitHub stays the only store under the zero-cost rule.

## Release discovery vs file storage

Release discovery (which versions exist, notes, channel) comes from the GitHub REST API, cached with ETags (a few
requests per player per hour at most). File storage is separate and swappable as above. Steam would replace both for
Steam players (FUTURE_STEAM_MIGRATION.md).
