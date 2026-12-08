# Private playtesting guide (owner)

Playtest builds live in the **private** repo `m3ll0wSm0ke/DMTVR-Playtest`. They are never on a public link: GitHub
only serves them to accounts that have access, with that person's own sign-in.

## How a tester gets access

1. The friend makes a free GitHub account and tells you the username.
2. Invite them: github.com/m3ll0wSm0ke/DMTVR-Playtest, Settings, Collaborators, **Add people**
   (or `gh api -X PUT repos/m3ll0wSm0ke/DMTVR-Playtest/collaborators/<username>`).
3. They accept the invitation (email or github.com/notifications).
4. In the launcher: Settings, **Sign in with GitHub**, enter the code at github.com/login/device, approve
   "D.M.TVR Launcher", then pick the **PLAYTEST** channel.

People who already collaborate on the game source get playtest access automatically: `tools/sync_playtest_access.sh`
runs after every playtest release (add-only; it never removes anyone).

Note: on a personal account, a private repo's collaborators all get the same (write) role; read-only roles need a
GitHub organization (also free). Testers only use the releases; there's no source in that repo.

## How sign-in stays safe

- The launcher uses the **D.M.TVR Launcher GitHub App** with the device flow: no password and no secret in the
  launcher. The app only asks for read access to repository contents, and a token can only see repos the person can
  already see. The app must be installed on DMTVR-Playtest (github.com/settings/installations) for downloads to work.
- The tester's token is stored only on their PC, encrypted for their Windows account, and never logged. **Sign out**
  in Settings deletes it.
- Testers who don't sign in simply stay on Stable.

## Removing a tester

Remove them from DMTVR-Playtest's collaborators. If they also collaborate on the game source, remove them there too,
or the sync adds them back with the next playtest release. Their launcher loses playtest access at its next check; it
never deletes a build they already installed.

## Choosing who gets a particular release

The playtest repo shares every release with every tester. To give one build to a smaller group, create another
private repo (e.g. `DMTVR-Playtest-Inner`), invite only those people, add it as a channel in `launcher.config.json`
and publish that build there. Both are free.
