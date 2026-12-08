#!/usr/bin/env bash
# Builds the launcher, signs its launcher manifest and publishes it as a GitHub Release on the public
# DMTVR-Launcher repo. Installed launchers find it there and update themselves.
#
#   tools/publish_launcher.sh
#
# The version is <Version> in Directory.Build.props (bump it first); the notes are docs/release-notes/launcher-<version>.md
# (the same file the GitHub Actions release workflow uses). Refuses to publish uncommitted or unpushed code,
# a version that already exists, or a build whose tests fail. The private signing key is never uploaded.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
source "$HERE/env.sh"
KEY="${SIGNING_KEY:-E:/Unity Project D.M.TVR/SigningKeys/dmtvr-2026-12.private.pem}"
KEY_ID="${SIGNING_KEY_ID:-dmtvr-2026-12}"
REPO=m3ll0wSm0ke/DMTVR-Launcher
[ -f "$KEY" ] || { echo "signing key not found: $KEY" >&2; exit 1; }

cd "$ROOT"
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)
[ -n "$VERSION" ] || { echo "no <Version> in Directory.Build.props" >&2; exit 1; }
NOTES="docs/release-notes/launcher-$VERSION.md"
[ -f "$NOTES" ] || { echo "write $NOTES first" >&2; exit 1; }
[ -z "$(git status --porcelain)" ] || { echo "commit your changes first" >&2; exit 1; }
git fetch -q origin
[ "$(git rev-parse HEAD)" = "$(git rev-parse origin/main)" ] || { echo "push main first (the release must match public source)" >&2; exit 1; }
gh release view "v$VERSION" --repo "$REPO" >/dev/null 2>&1 && { echo "v$VERSION already exists on $REPO" >&2; exit 1; }

dotnet test -nologo -v q
rm -rf publish
dotnet publish src/DMTVR.Launcher.App -c Release -o publish -v q -nologo
OUT="E:/Unity Project D.M.TVR/_work/launcher/launcher-release-$VERSION"
rm -rf "$OUT"
dotnet run --project src/DMTVR.Launcher.Publisher -c Release -v q -- sign-launcher \
  --exe "publish/DMTVR Launcher.exe" --out "$OUT" --key "$KEY" --key-id "$KEY_ID"
gh release create "v$VERSION" --repo "$REPO" --title "D.M.TVR Launcher $VERSION" --notes-file "$NOTES" --target main \
  "$OUT/DMTVR-Launcher.exe" "$OUT/launcher-manifest.json" "$OUT/launcher-manifest.json.sig"
gh release view "v$VERSION" --repo "$REPO" --json assets --jq '.assets[] | "\(.name) \(.size) \(.state)"'
echo "published launcher v$VERSION"
