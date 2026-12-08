# Security and signing

## What protects players today (free)

1. **Signed release manifests.** Every game release carries `dmtvr-manifest.json` and a detached ECDSA P-256
   signature. The launcher embeds the trusted **public** keys (`manifestKeys` in `launcher.config.json`) and refuses a
   release whose signature doesn't verify, before downloading anything else.
2. **Checksum chain.** The signed manifest lists the SHA-256 and size of every pack and every file. Packs are checked
   after download, files after extraction and again before they're moved into place. Swapping a pack *and* its
   checksum is caught, because the checksum list itself is signed.
3. **Signed launcher updates.** The launcher only replaces itself with an exe whose SHA-256 and size match a
   `launcher-manifest.json` signed with the same kind of key.
4. **Safe extraction.** Paths are checked before anything is written: no absolute paths, no `..`, no drive letters,
   no names Windows would alias (trailing dots/spaces, device names), nothing under the launcher's own `.dmtvr` folder,
   never inside protected paths (`Saves/`, `Logs/`, caches). Extraction only goes into a staging folder.
5. **HTTPS only**, to `github.com` / `api.github.com` (and GitHub's own redirect to its storage). Plain HTTP is refused.
6. **Crash-safe changes.** Install = one atomic folder move; update/repair/rollback = a journal of re-runnable steps.
7. **No admin rights**, ever. Windows and Program Files are refused as install folders. Defender and SmartScreen are
   never changed or bypassed.
8. **No secrets in the app.** The GitHub App client ID is public by design (device flow needs no secret). A
   playtester's own token is stored only on their PC, encrypted for their Windows account (DPAPI), and is never put in
   logs or the diagnostics export.
9. **Privacy.** The launcher sends nothing except requests to GitHub for releases and downloads. No analytics. The
   diagnostics zip is saved where the player chooses and is never uploaded.

## Where the private signing key lives

- On the publishing PC, outside every repository and every zip, next to (and treated like) the game's dev key.
- Optionally, a copy as the `MANIFEST_SIGNING_KEY` secret of a protected `release` environment in the
  DMTVR-Launcher repository (only if the owner approves; see RELEASE_PUBLISHING_GUIDE.md). Never in source, never in
  the Unity project, never in a build.
- **Key rotation:** make a new key, add its public key to `manifestKeys` (keep the old one), release a launcher with
  both, then sign new releases with the new key. Remove the old public key once no supported launcher needs it.
- **If the key leaks:** release a launcher whose `manifestKeys` no longer contains it, sign everything newer with a
  new key, and delete releases signed with the old one.

## Windows code signing (SmartScreen)

The launcher exe is **not Authenticode-signed**. That does not affect the checks above; it means Windows SmartScreen
shows "Windows protected your PC" (More info, Run anyway) for new downloads. Signing does **not** remove that warning
straight away either: with a standard certificate, SmartScreen still warns until the signed files have built up
download reputation. Nothing here claims otherwise.

Options researched 2026-12-08 (prices change; check before buying):

| Option | Cost | Notes |
|---|---|---|
| Stay unsigned | Free | Fine for friends. Players click "Run anyway" once per new version. |
| SignPath Foundation (open source) | Free | For OSI-licensed open-source projects with a public repo and an automated build. The certificate is issued to SignPath Foundation (it shows as the publisher); signed releases must credit SignPath; MFA required for the team. The launcher repo is public, but it has no open-source license yet: the owner would have to choose one first. |
| Azure Artifact Signing (formerly Trusted Signing) | Monthly fee (Basic: 5,000 signatures/month, Premium: 100,000) | Billing starts when the account is created and isn't prorated. The public price page doesn't show the amount; check the Azure calculator. Identity validation required. **Paid: needs the owner's yes.** |
| OV code-signing certificate | about $65 to $440+ per year depending on the reseller | Private key must be on a hardware token or cloud HSM (CA/Browser Forum rule since 2023). Certificates now last at most about 15 months. Reputation still builds over time. |
| EV code-signing certificate | about $400+ per year | Microsoft's current guidance: no longer worth paying extra only to avoid SmartScreen. |

**Recommendation:** stay unsigned while the launcher goes to friends. Before a wide public launch, either apply to
SignPath Foundation (free, if the owner is willing to open-source the launcher under an OSI license) or pick a paid
option with the owner's approval.

Sources: Microsoft Learn "Code signing options"; azure.microsoft.com Artifact Signing pricing; signpath.org; SSL.com,
SSL Dragon and DigiCert reseller listings.
