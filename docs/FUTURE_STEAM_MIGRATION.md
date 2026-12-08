# Future Steam migration

Nothing Steam is built or paid for now. The launcher doesn't depend on Steam, and Steam won't depend on the launcher.

## What carries over

- **The build folder.** SteamPipe uploads a folder as a *depot*. The same `Builds/<name>` folder the publish script
  packs today can be uploaded unchanged (the same exclusions apply: no saves, logs, caches, dev key, IL2CPP backup).
- **Versions.** The SemVer game version becomes the build description / branch name on Steam.
- **Channels.** Stable = Steam's default branch; playtest = a password-protected beta branch, or Steam Playtest.
- **Release notes.** The same New features / Improvements / Fixes / Known issues text becomes a Steam event/news post.
- **Verification.** Steam has its own file verification ("Verify integrity of game files"); the launcher's signed
  manifest isn't needed there.

## What changes

- Steam players get updates through Steam; the launcher stays for players who got the game outside Steam (or is
  retired, the owner's choice).
- A Steamworks partner account and the **$100 Steam Direct fee per app** (recoupable after $1,000 revenue). Paid:
  only when the owner decides.
- Upload with SteamCMD (`steamcmd +login ... +run_app_build app_build.vdf`) from the PC: credentials stay on the PC
  (or a protected Actions secret, if the owner approves).

## Steps when the time comes

1. Owner creates the Steamworks account and pays the app fee.
2. Write `app_build.vdf` / `depot_build.vdf` pointing at the build folder with the same exclusions.
3. Add a `--steam` option to the publish script that runs SteamCMD after the checks it already does.
4. Set up the beta branch for playtesters.

Reference: https://partner.steamgames.com/doc/home (SteamPipe, Steam Playtest).
