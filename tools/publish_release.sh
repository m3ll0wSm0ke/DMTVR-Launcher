#!/usr/bin/env bash
# Packs a finished Windows build into signed launcher packages and publishes them as a GitHub Release.
# Only run this when the owner has said to release that build.
#
#   tools/publish_release.sh --build <Builds/name> --version 0.9.1 --channel playtest --title "D.M.TVR 0.9.1 (name)" --notes <notes.md>
#   (stable also needs --confirm-tested: the build was played and smoke-tested; a public release is never untested)
# Notes: start from docs/release-notes/GAME_TEMPLATE.md (New features / Improvements / Fixes / Known issues).
# Optional --background <image.jpg>: the launcher shows it as its background while this is the newest release (max 8 MB).
#
# playtest -> private DMTVR-Playtest repo, marked pre-release, then playtest access is synced.
# stable   -> public DMTVR-Releases repo (the owner picks the first public build).
# The private signing key stays outside every repo (SIGNING_KEY, default below); it is never uploaded.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
source "$HERE/env.sh"
KEY="${SIGNING_KEY:-E:/Unity Project D.M.TVR/SigningKeys/dmtvr-2026-12.private.pem}"
KEY_ID="${SIGNING_KEY_ID:-dmtvr-2026-12}"
BUILD= VERSION= CHANNEL= TITLE= NOTES= TESTED= ART=
while [ $# -gt 0 ]; do
  case "$1" in
    --build) BUILD="$2"; shift 2;; --version) VERSION="$2"; shift 2;; --channel) CHANNEL="$2"; shift 2;;
    --title) TITLE="$2"; shift 2;; --notes) NOTES="$2"; shift 2;; --confirm-tested) TESTED=1; shift;;
    --background) ART="$2"; shift 2;;
    *) echo "unknown argument: $1" >&2; exit 2;;
  esac
done
[ -n "$BUILD" ] && [ -n "$VERSION" ] && [ -n "$CHANNEL" ] && [ -n "$TITLE" ] && [ -f "$NOTES" ] || { echo "need --build --version --channel --title --notes" >&2; exit 2; }
case "$CHANNEL" in
  playtest) REPO=m3ll0wSm0ke/DMTVR-Playtest; PRE=--prerelease;;
  stable)   REPO=m3ll0wSm0ke/DMTVR-Releases; PRE=;;
  *) echo "channel must be playtest or stable" >&2; exit 2;;
esac
[ -f "$KEY" ] || { echo "signing key not found: $KEY" >&2; exit 1; }
if [ -n "$ART" ]; then
  [ -f "$ART" ] && [ "$(stat -c %s "$ART")" -le 8388608 ] || { echo "background must be an image file of at most 8 MB" >&2; exit 1; }
  head -c 3 "$ART" | od -An -tx1 | grep -q "ff d8 ff" || { echo "background must be a JPEG" >&2; exit 1; }
fi
[ "$CHANNEL" = stable ] && [ -z "$TESTED" ] && { echo "stable releases need --confirm-tested (play + smoke-test the build first)" >&2; exit 1; }
# The build must be complete: the game exe, the Unity player and the data folder.
for need in DMTVR.exe UnityPlayer.dll DMTVR_Data/globalgamemanagers; do
  [ -e "$BUILD/$need" ] || { echo "incomplete build: $BUILD/$need is missing" >&2; exit 1; }
done
# Only newer versions: the launcher never offers an older build as an update.
NEWEST=$(gh release list --repo "$REPO" --limit 50 --json tagName --jq '.[].tagName' | sed 's/^v//' | sort -V | tail -1)
if [ -n "$NEWEST" ]; then
  HIGHER=$(printf '%s\n%s\n' "$NEWEST" "$VERSION" | sort -V | tail -1)
  if [ "$HIGHER" != "$VERSION" ] || [ "$NEWEST" = "$VERSION" ]; then
    echo "version $VERSION is not newer than $NEWEST on $REPO" >&2; exit 1
  fi
fi
gh release view "v$VERSION" --repo "$REPO" >/dev/null 2>&1 && { echo "v$VERSION already exists on $REPO" >&2; exit 1; }

OUT="E:/Unity Project D.M.TVR/_work/launcher/release-$VERSION"
rm -rf "$OUT"
dotnet run --project "$HERE/../src/DMTVR.Launcher.Publisher" -c Release -v q -- pack \
  --build "$BUILD" --version "$VERSION" --channel "$CHANNEL" --out "$OUT" --key "$KEY" --key-id "$KEY_ID"
[ -n "$ART" ] && cp "$ART" "$OUT/launcher-background.jpg"
# GitHub's per-file limit is 2 GiB and a release holds at most 1000 files; the storage budget is our own zero-cost line.
PACKS=$(ls "$OUT"/win64-pack-*.zip | wc -l)
[ "$PACKS" -le 900 ] || { echo "$PACKS packs: too many files for one GitHub release" >&2; exit 1; }
for f in "$OUT"/win64-pack-*.zip; do
  [ "$(stat -c %s "$f")" -lt 2147483648 ] || { echo "$f is over GitHub's 2 GiB file limit" >&2; exit 1; }
done
"$HERE/storage_usage.sh" --check "$(du -cb "$OUT" | tail -1 | cut -f1)"
# Belt and braces: the manifest must never list player data, caches or the dev key.
if grep -o '"path": "[^"]*"' "$OUT/dmtvr-manifest.json" | grep -qiE 'UWBCache|"Saves/|"Logs/|DevKey|BurstDebug'; then
  echo "manifest lists private files; refusing to publish" >&2; exit 1
fi
( cd "$OUT" && gh release create "v$VERSION" --repo "$REPO" $PRE --title "$TITLE" --notes-file "$NOTES" \
    dmtvr-manifest.json dmtvr-manifest.json.sig win64-pack-*.zip $( [ -n "$ART" ] && echo launcher-background.jpg ) )
gh release view "v$VERSION" --repo "$REPO" --json assets --jq '.assets[] | "\(.name) \(.size) \(.state)"'
[ "$CHANNEL" = playtest ] && "$HERE/sync_playtest_access.sh"
echo "published v$VERSION to $REPO"
