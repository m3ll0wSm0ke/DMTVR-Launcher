# Troubleshooting

Logs: Settings, **Open logs** (`%LOCALAPPDATA%\D.M.TVR Launcher\logs`). **Export diagnostics** saves the logs,
versions and a quick network check to a zip **you** choose; nothing is sent anywhere. Share it only if you want to.

| Problem | What to do |
|---|---|
| "Windows protected your PC" | The launcher isn't code-signed yet. More info, Run anyway (only for the file from the official releases page). |
| "Couldn't reach GitHub" / offline | Check the connection. The launcher keeps showing the last release it knew about; downloads resume once you're back online. |
| "GitHub's hourly limit was reached" | GitHub allows 60 checks an hour per network without sign-in. Wait for the time shown; the launcher won't ask before then. |
| Download stops or is slow | It resumes by itself (retries with back-off). Check Settings, Download speed isn't limited. Pausing and resuming keeps what's already downloaded. |
| "failed its checksum" / "signature" | The download didn't match the signed release (damaged in transit, or not an official file). Nothing was installed. Try again; if it repeats, report it with Export diagnostics. |
| "Not enough space" | The panel shows what's needed; free space or pick another drive. Partly downloaded data on that drive counts toward it. |
| "Close D.M.TVR first" | Updates and repairs wait while the game runs; close it and click again. |
| Game won't start / crashes at once | Settings, **Verify files**, then **Repair** if anything is damaged or missing. |
| An update broke something | Settings, **Roll back** puts the previous version back (it's kept after each update). |
| Launcher closed during an update / power cut | Start it again: an interrupted update is finished (or rolled back) automatically before anything else. |
| Playtest channel missing | Sign in with GitHub in Settings; the account must have accepted the playtest invitation (check your GitHub email/notifications). |
| Sign-in code expired | Click Sign in again; codes last about 15 minutes. |
| Steam Deck: "Manifest key ... is not a valid ECDSA public key" | That was launcher 1.0.0 under Proton. Download 1.0.1 or newer and replace the file Steam points to. |
| Settings look wrong | Settings, **Reset launcher settings** (two clicks). Game files and saves aren't touched. |
| Launcher can't update itself | It's in a folder it can't write to; the footer link downloads the new version instead. Installing the launcher (first-run offer) avoids this. |
