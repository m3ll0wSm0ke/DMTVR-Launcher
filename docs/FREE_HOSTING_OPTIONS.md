# Free hosting options

Researched 2026-12-08 from the providers' own documentation. Free tiers change; re-check before relying on them.
Nothing here has been signed up for except GitHub (already used).

| Provider | Free part | What happens past it | Zero-cost guarantee? | Verdict |
|---|---|---|---|---|
| **GitHub Releases** | Files under 2 GiB each, up to 1000 per release. GitHub's docs: "There is no limit on the total size of a release, nor bandwidth usage." Private repos and collaborators are free. | No metered billing exists for release assets. | **Yes** (as documented today). | **Used.** Own storage budget as a safety line (STORAGE_USAGE_AND_LIMITS.md). |
| GitHub Git LFS | Small free storage/bandwidth quota | Metered / blocked | No | Not used for builds. |
| **Cloudflare R2** | 10 GB-month storage, 1 M Class A + 10 M Class B operations per month, free egress | Billed per unit ($0.015-0.0185/GB-month, $4.50/M Class A, $0.36/M Class B); no $0 spending cap. `r2.dev` public URLs are rate-limited and meant for development; production needs a custom domain. | **No**: 10 GB holds only a handful of builds, then it bills. | Designed for, **off**. Only with the owner's explicit yes, and a usage ledger that stops uploads before the free tier ends. |
| Backblaze B2 | 10 GB storage; egress free up to 3x stored | Billed per GB | Unverified (its caps page couldn't be read) | Not recommended until a hard $0 cap is confirmed. |
| Steam | No storage/bandwidth charges stated | n/a | $100 one-time app fee (Steam Direct) | Future, for public release (FUTURE_STEAM_MIGRATION.md). |

## Expected cost at different usage levels (current setup)

| Situation | GitHub Releases cost |
|---|---|
| 5 friends, a build a week (~2 GB each) | $0 |
| 100 players downloading every update | $0 (no bandwidth billing) |
| 50 GB builds | $0; a 50 GB build is about 27 packs |
| Many old builds kept | $0, but the storage budget warns at 80% and blocks new uploads at 100% until old releases are deleted |

What could cost money, and is never done without the owner's approval: R2 or any other paid storage, a domain, a
code-signing certificate or Azure Artifact Signing, a GitHub paid plan, Steam's app fee.
