Fixes from the first Steam Deck run of 1.0.2.

**Already on 1.0.2?** Open it: it updates itself (or replace the exe your Steam shortcut points to).

## Fixes
- **"Negating the minimum value of a twos complement number is invalid":** pushing the right stick all the way crashed the controller code. Fixed; and if reading the controller ever fails again, controller navigation switches off and the error goes to the log, without a pop-up.
- **Sign-in code:** it's copied for you as soon as it appears, and a **Copy code** button copies it again, so you can paste it on GitHub's page.
- **"Release repository not found or no access" after signing in:** the message now says what to fix. The repository has to be added to the "D.M.TVR Launcher" GitHub App (github.com/settings/installations, Configure, Repository access), and the player's account needs access to the repository.

## Known issues
- Not code-signed: Windows SmartScreen asks once per new version (More info, Run anyway).
