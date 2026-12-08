#!/usr/bin/env bash
# Owner 2026-12-09: the launcher always installs the LATEST RELEASE OF THE GAME REPO (m3ll0wSm0ke/DMTVRPROJECT).
# Run after a game build's normal GitHub Release exists there (tag = build name, DMTVR-latest.zip + DMTVR-Quest.apk):
# this adds the launcher's files to that same release, so launchers update to it on their next start.
#
#   tools/attach_to_game_release.sh --build "<Builds/name>" --tag <release tag> [--version X.Y.Z]
#
# Adds: dmtvr-manifest.json (+ .sig, signed with the key outside every repo), win64-pack-*.zip and
# dmtvr-version-X.Y.Z.txt (the version for a build-name tag; it must match the signed manifest).
# The version defaults to the next minor after tools/game-version.txt (the last attached one) and must be higher:
# the launcher only offers newer versions.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
source "$HERE/env.sh"
REPO=m3ll0wSm0ke/DMTVRPROJECT
KEY="${SIGNING_KEY:-E:/Unity Project D.M.TVR/SigningKeys/dmtvr-2026-12.private.pem}"
KEY_ID="${SIGNING_KEY_ID:-dmtvr-2026-12}"
LAST_FILE="$HERE/game-version.txt"
BUILD= TAG= VERSION=
while [ $# -gt 0 ]; do
  case "$1" in
    --build) BUILD="$2"; shift 2;; --tag) TAG="$2"; shift 2;; --version) VERSION="$2"; shift 2;;
    *) echo "unknown argument: $1" >&2; exit 2;;
  esac
done
[ -n "$BUILD" ] && [ -n "$TAG" ] || { echo "need --build and --tag" >&2; exit 2; }
[ -f "$KEY" ] || { echo "signing key not found: $KEY" >&2; exit 1; }
gh release view "$TAG" --repo "$REPO" >/dev/null || { echo "no release $TAG on $REPO (make the game release first)" >&2; exit 1; }
for need in DMTVR.exe UnityPlayer.dll DMTVR_Data/globalgamemanagers; do
  [ -e "$BUILD/$need" ] || { echo "incomplete build: $BUILD/$need is missing" >&2; exit 1; }
done
LAST=$(cat "$LAST_FILE" 2>/dev/null || echo 0.0.0)
if [ -z "$VERSION" ]; then
  IFS=. read -r MA MI _ <<< "$LAST"; VERSION="$MA.$((MI + 1)).0"
fi
HIGHER=$(printf '%s\n%s\n' "$LAST" "$VERSION" | sort -V | tail -1)
if [ "$HIGHER" != "$VERSION" ] || [ "$LAST" = "$VERSION" ]; then echo "version $VERSION is not newer than $LAST" >&2; exit 1; fi

OUT="E:/Unity Project D.M.TVR/_work/launcher/release-$VERSION"
rm -rf "$OUT"
dotnet run --project "$HERE/../src/DMTVR.Launcher.Publisher" -c Release -v q -- pack \
  --build "$BUILD" --version "$VERSION" --channel stable --out "$OUT" --key "$KEY" --key-id "$KEY_ID"
for f in "$OUT"/win64-pack-*.zip; do
  [ "$(stat -c %s "$f")" -lt 2147483648 ] || { echo "$f is over GitHub's 2 GiB file limit" >&2; exit 1; }
done
if grep -o '"path": "[^"]*"' "$OUT/dmtvr-manifest.json" | grep -qiE 'UWBCache|"Saves/|"Logs/|DevKey|BurstDebug'; then
  echo "manifest lists private files; refusing to publish" >&2; exit 1
fi
printf '%s\n' "$VERSION" > "$OUT/dmtvr-version-$VERSION.txt"
# Replace launcher files left from an earlier attempt on this release (the game's zip and APK are never touched).
for old in $(gh release view "$TAG" --repo "$REPO" --json assets --jq '.assets[].name' | grep -E '^(dmtvr-manifest\.json(\.sig)?|win64-pack-[0-9]+\.zip|dmtvr-version-.*\.txt)$' || true); do
  gh release delete-asset "$TAG" "$old" --repo "$REPO" --yes
done
( cd "$OUT" && gh release upload "$TAG" --repo "$REPO" dmtvr-manifest.json dmtvr-manifest.json.sig win64-pack-*.zip "dmtvr-version-$VERSION.txt" )
printf '%s\n' "$VERSION" > "$LAST_FILE"
gh release view "$TAG" --repo "$REPO" --json assets --jq '.assets[] | "\(.name) \(.size) \(.state)"'
echo "attached launcher files (v$VERSION) to $REPO $TAG; commit tools/game-version.txt"
