#!/usr/bin/env bash
# Gives everyone who has access to the private game source repo access to the playtest
# releases repo. Note: a private repo on a personal GitHub account has one collaborator level
# (write); read-only roles need a GitHub organization. Everyone synced here already has write
# access to the source repo, so this grants nothing new. Add-only: people invited to playtest on their own are never removed.
# Runs with the publisher's own `gh` login; no token is stored anywhere.
# Usage: tools/sync_playtest_access.sh [--dry-run]
set -euo pipefail
SOURCE="m3ll0wSm0ke/DMTVRPROJECT"
PLAYTEST="m3ll0wSm0ke/DMTVR-Playtest"
DRY=${1:-}

want=$( { gh api --paginate "repos/$SOURCE/collaborators" --jq '.[].login'; } | sort -u)
have=$( { gh api --paginate "repos/$PLAYTEST/collaborators" --jq '.[].login';
          gh api --paginate "repos/$PLAYTEST/invitations" --jq '.[].invitee.login'; } | sort -u)

added=0
for user in $(comm -23 <(echo "$want") <(echo "$have")); do
  if [ "$DRY" = "--dry-run" ]; then echo "would invite: $user"; continue; fi
  gh api -X PUT "repos/$PLAYTEST/collaborators/$user" --silent
  echo "invited: $user"
  added=$((added+1))
done
echo "playtest access in sync ($added new)."
