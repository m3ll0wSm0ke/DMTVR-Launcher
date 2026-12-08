# Installation guide (players)

## 1. Get the launcher

Download `DMTVR-Launcher.exe` from the newest release at
https://github.com/m3ll0wSm0ke/DMTVR-Launcher/releases and run it.

**"Windows protected your PC":** the launcher isn't code-signed yet (see SECURITY_AND_SIGNING.md), so Windows
SmartScreen shows this the first time. Click **More info**, then **Run anyway**. Only do this for a file you
downloaded from the address above. Don't turn off SmartScreen or Defender; nothing here needs that.

## 2. Install the launcher (recommended)

On first start it asks **Install the launcher?**

- **Install**: copies itself to `%LOCALAPPDATA%\Programs\D.M.TVR Launcher`, adds a Start menu entry (and a Desktop
  shortcut if you leave that on) and an entry in Windows' installed apps. No administrator rights. It then restarts
  from there, and you can delete the downloaded file.
- **Just run it from here**: works the same, it just stays where you put it.

## 3. Install the game

Click **INSTALL**. The panel shows the download size, size on disk and free space. **Change** picks another folder
(any drive; not Windows or Program Files). The download can be paused, and if the launcher or the PC is closed it
carries on from where it stopped next time.

Already have the game unzipped somewhere? Settings, **Locate game**, pick the folder with `DMTVR.exe`, then
**Verify files**: once every file matches the release, the launcher manages it like its own install.

## 4. Play

**PLAY**, with **VR** or **FLAT SCREEN** next to it. Extra launch options are in Settings.

## Playtest builds (friends only)

Settings, **Sign in with GitHub**: the launcher shows a short code; enter it at github.com/login/device. Your GitHub
account needs to have been invited to the playtest builds (see PRIVATE_PLAYTESTING_GUIDE.md). Then switch **Release
channel** to **PLAYTEST**. Stable is the default; you are never moved to playtest builds unless you pick it.

## Steam Deck / Linux (Proton)

Add `DMTVR-Launcher.exe` to Steam (Desktop Mode: Steam, Games, Add a Non-Steam Game), then in its Properties,
Compatibility, tick "Force the use of a specific Steam Play compatibility tool" and pick Proton. Launcher 1.0.1 or
newer is needed (1.0.0 stops at start with a "not a valid ECDSA public key" message under Proton). There's no
"Install the launcher?" step on Proton; the launcher updates itself where Steam points to.

## Uninstall

Windows Settings, Apps, **D.M.TVR Launcher**, Uninstall (or Settings in the launcher, **Uninstall launcher**). The
game and your saves are left where they are; delete the game folder yourself if you want it gone.


## Steam Deck notes (launcher 1.0.2)

- The launcher ships its own fonts and draws in software mode under Proton (no more empty boxes or black window).
- Controls: D-pad / left stick move, A press, B back, Start / Menu opens Settings, LB / RB jump, right stick scrolls.
- D.M.TVR's builds are private on GitHub: press **Sign in with GitHub**, open the address shown on a phone or PC and type the code.
