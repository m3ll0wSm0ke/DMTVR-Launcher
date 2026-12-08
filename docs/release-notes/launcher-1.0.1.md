Fixes the launcher on Steam Deck / Linux (Proton).

**Download `DMTVR-Launcher.exe` below.** If you added 1.0.0 to Steam as a non-Steam game, replace that file with this one (same name, same place); from now on the launcher updates itself.

## Fixes
- **Steam Deck / Proton:** the launcher stopped at start with "Manifest key 'dmtvr-2026-12' is not a valid ECDSA public key". Proton's Windows layer can't load that kind of key, so the launcher now checks release signatures with its own built-in verifier when the system one is missing. Releases are checked exactly as strictly as on Windows.
- Under Proton the launcher no longer offers to install itself into a Windows user folder (Steam's shortcut keeps pointing at the right file).

## Known issues
- Not code-signed: Windows SmartScreen asks once per new version (More info, Run anyway).
- Steam Deck support is new: the launcher starts and checks releases there; tell us if anything else misbehaves (Settings, Export diagnostics).
