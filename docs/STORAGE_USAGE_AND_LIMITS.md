# Storage usage and limits

## Limits that apply (GitHub Releases)

| Limit | Value | How it's enforced |
|---|---|---|
| File size | under 2 GiB per asset | packs are built under 1.9 GiB; `publish_release.sh` refuses anything at 2 GiB |
| Files per release | 1000 | the publish script refuses above 900 packs |
| Total storage / bandwidth | none stated, never billed | our own budget, below |
| API requests | 60/hour per IP without sign-in, 5,000/hour signed in | the launcher caches (ETag, 10-minute reuse), honours rate-limit reset times, and never retries before them |

## The storage budget (our own zero-cost safety line)

`tools/storage_usage.sh` adds up every release asset in the playtest and stable repos:

```
$ tools/storage_usage.sh
m3ll0wSm0ke/DMTVR-Playtest         1 releases      0.78 GB
m3ll0wSm0ke/DMTVR-Releases         0 releases      0.00 GB
total 0.78 GB of a 100 GB budget (0%)
```

- `DMTVR_STORAGE_BUDGET_GB` (default **100**) and `DMTVR_STORAGE_WARN_PERCENT` (default **80**) are the configurable
  budget and safety margin.
- `publish_release.sh` runs it with the size of the new upload first: past the warning margin it warns; past the
  budget it **refuses to upload** (exit 1) until old releases are deleted or the owner raises the budget. It never
  moves anything to another provider by itself.

## Downloads and requests

GitHub doesn't bill or cap release downloads, so there is nothing to meter on the player side. The launcher keeps its
own request use low (one cached check per start, one when the player clicks Check for updates).

## If a paid-capable store is ever enabled (R2 etc.)

Only with the owner's yes. Then the publish side keeps a ledger of GB stored and operations per month against the
free tier with the same margin, and refuses uploads before the free tier ends, instead of letting usage bill.
