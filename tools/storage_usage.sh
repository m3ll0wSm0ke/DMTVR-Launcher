#!/usr/bin/env bash
# Storage use of the game's release repos (GitHub Releases), against a budget the owner sets.
# GitHub states no total-size or bandwidth limit for release assets and never bills for them, so the budget is our
# own safety line (zero-cost rule): warn at WARN_PERCENT, refuse new uploads past 100% until old releases are removed.
#
#   tools/storage_usage.sh                 # report
#   tools/storage_usage.sh --check <bytes> # exit 1 if adding <bytes> would pass the budget (used by publish_release.sh)
#
# Settings (environment): DMTVR_STORAGE_BUDGET_GB (default 100), DMTVR_STORAGE_WARN_PERCENT (default 80).
set -euo pipefail
BUDGET_GB="${DMTVR_STORAGE_BUDGET_GB:-100}"
WARN="${DMTVR_STORAGE_WARN_PERCENT:-80}"
REPOS=(m3ll0wSm0ke/DMTVR-Playtest m3ll0wSm0ke/DMTVR-Releases)
ADD=0; [ "${1:-}" = --check ] && ADD="${2:?--check needs a byte count}"

total=0
for r in "${REPOS[@]}"; do
  n=$(gh api --paginate "repos/$r/releases?per_page=100" --jq '[.[].assets[].size] | add // 0' | awk '{s+=$1} END {print s+0}')
  c=$(gh api --paginate "repos/$r/releases?per_page=100" --jq 'length' | awk '{s+=$1} END {print s+0}')
  printf '%-32s %3d releases  %8.2f GB\n' "$r" "$c" "$(awk "BEGIN{print $n/1e9}")"
  total=$((total + n))
done
budget=$(awk "BEGIN{printf \"%d\", $BUDGET_GB*1e9}")
after=$((total + ADD))
pct=$(awk "BEGIN{printf \"%d\", 100*$after/$budget}")
printf 'total %.2f GB%s of a %s GB budget (%d%%)\n' "$(awk "BEGIN{print $after/1e9}")" \
  "$([ "$ADD" -gt 0 ] && printf ' after this upload')" "$BUDGET_GB" "$pct"
if [ "$after" -gt "$budget" ]; then
  echo "OVER BUDGET: no new uploads. Delete old releases (gh release delete <tag> --repo <repo> --cleanup-tag) or raise DMTVR_STORAGE_BUDGET_GB." >&2
  exit 1
elif [ "$pct" -ge "$WARN" ]; then
  echo "warning: past ${WARN}% of the storage budget; consider deleting old releases." >&2
fi
