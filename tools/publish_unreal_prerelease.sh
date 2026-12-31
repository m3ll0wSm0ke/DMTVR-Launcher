#!/usr/bin/env bash
# Owner 2026-12-31: a pre-release of the Unreal version (D.M.TVR 2.0) on the private game repo, for the launcher's PLAYTEST
# channel. Only when the owner says so. The stable release there is not touched and stays "latest".
#
#   tools/publish_unreal_prerelease.sh --build "<folder with Headset/ and Flat/>" --version 2.0.0-pre.N --notes notes.md [--dry]
#
# --dry packs, signs and verifies, and uploads nothing.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
source "$HERE/env.sh"
REPO=m3ll0wSm0ke/DMTVRPROJECT
KEY="${SIGNING_KEY:-E:/Unity Project D.M.TVR/SigningKeys/dmtvr-2026-12.private.pem}"
KEY_ID="${SIGNING_KEY_ID:-dmtvr-2026-12}"
BUILD= VERSION= NOTES= DRY= ZIP=
while [ $# -gt 0 ]; do
  case "$1" in
    --build) BUILD="$2"; shift 2;; --version) VERSION="$2"; shift 2;; --notes) NOTES="$2"; shift 2;; --dry) DRY=1; shift;; --zip) ZIP="$2"; shift 2;;
    *) echo "unknown argument: $1" >&2; exit 2;;
  esac
done
case "$VERSION" in *-*) ;; *) echo "a pre-release needs a version like 2.0.0-pre.1" >&2; exit 2;; esac
[ -f "$BUILD/Headset/DMTVR.exe" ] && [ -f "$BUILD/Flat/DMTVRFlat.exe" ] || { echo "incomplete build: $BUILD" >&2; exit 1; }
[ -f "$NOTES" ] || { echo "need --notes" >&2; exit 2; }
[ "$(gh repo view "$REPO" --json visibility --jq .visibility)" = PRIVATE ] || { echo "$REPO is not private; stopped" >&2; exit 1; }
gh release view "v$VERSION" --repo "$REPO" >/dev/null 2>&1 && { echo "v$VERSION exists already" >&2; exit 1; }
OUT="E:/Unity Project D.M.TVR/_work/launcher/release-$VERSION"
rm -rf "$OUT"
dotnet run --project "$HERE/../src/DMTVR.Launcher.Publisher" -c Release -v q -- pack \
  --build "$BUILD" --version "$VERSION" --channel playtest --executable Headset/DMTVR.exe --out "$OUT" --key "$KEY" --key-id "$KEY_ID" | tail -1
if grep -o '"path": "[^"]*"' "$OUT/dmtvr-manifest.json" | grep -iE '/Saved/|/Logs/|webcache|DevKey|\.pdb"|\.pem"|\.log"|DebugFiles'; then
  echo "the build holds private or debug files; stopped" >&2; exit 1
fi
dotnet run --project "$HERE/../src/DMTVR.Launcher.Publisher" -c Release -v q -- verify --dir "$OUT"
[ -z "$DRY" ] || { ls -la "$OUT"; exit 0; }
# As a draft first: nobody is offered a half uploaded release
gh release create "v$VERSION" --repo "$REPO" --draft --prerelease --latest=false --title "D.M.TVR $VERSION" --notes-file "$NOTES"
( cd "$OUT" && for f in win64-pack-*.zip dmtvr-manifest.json dmtvr-manifest.json.sig; do gh release upload "v$VERSION" --repo "$REPO" "$f"; done )
[ -z "$ZIP" ] || gh release upload "v$VERSION" --repo "$REPO" "$ZIP"   # by hand: one zip, one folder, ready to play (owner 2026-12-31)
gh release edit "v$VERSION" --repo "$REPO" --draft=false --prerelease
gh release view "v$VERSION" --repo "$REPO" --json assets,isPrerelease,isDraft --jq '"pre-release \(.isPrerelease), draft \(.isDraft)", (.assets[] | "\(.name) \(.size) \(.state)")'
