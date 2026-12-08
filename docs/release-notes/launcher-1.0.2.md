The launcher now gets D.M.TVR straight from the game's own GitHub releases, fixes the old-folder update, and works much better on Steam Deck.

**Already on 1.0.1?** Just open it: it updates itself. Otherwise download `DMTVR-Launcher.exe` below (on Steam Deck, replace the file your Steam shortcut points to).

## New
- **Always the latest build:** the game now comes from the newest release on the game's GitHub repository (the same release that holds the zip and the Quest APK). Those builds are private, so the launcher shows **Sign in with GitHub**: use an account with access to the game repo.
- **Checks every time it opens** for a new game build and a new launcher (no switch for it any more).
- **Controller support** (Xbox pads and the Steam Deck's controls): D-pad / left stick move between buttons, A presses, B goes back, Start / Menu opens or closes Settings, LB / RB jump between sections, the right stick scrolls. A ring shows where you are while you use the pad.

## Fixes
- **Old game folder not updated:** a game folder you located by hand (Change folder) now shows **DOWNLOAD UPDATE** when a newer build exists. The launcher checks every file against the latest build and downloads only the files that differ, then keeps that folder up to date.
- **Steam Deck / Proton: empty boxes instead of icons, serif text:** the launcher used Windows-only fonts. It now ships its own fonts (Selawik and Barlow Semi Condensed, SIL Open Font License) and draws its icons, so it looks the same everywhere.
- **Steam Deck / Proton: black window:** under Proton the launcher now draws in software mode, which always shows the window.
- **Slow start on Steam Deck:** the launcher is now precompiled and no longer unpacks itself on every start (the file is bigger, the start is faster). The log records how long the window took to appear.

## Known issues
- Not code-signed: Windows SmartScreen asks once per new version (More info, Run anyway).
- The first start after an update can still take a little longer on Proton while it prepares; later starts are quicker. If it is still slow, send the log (Settings, Export diagnostics).
