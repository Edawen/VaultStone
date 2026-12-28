# Changelog

Version numbers are `vMAJOR.MINOR.PATCH`: PATCH for corrections, MINOR for new features, MAJOR when the owner of a server has to do something (for example a changed Settings.json).
The number is in `src/VaultStone.csproj`, `src/Meta.json` and here.

## v1.1.1 - 2026-12-28

- Corrected: **double-clicking a stone sometimes did nothing.** The vault opened and was closed again one second later, because the game showed the stone 2.4 m beside the place where the server had it. It depended on the order in which the game heard of things, so it came and went from one login to the next, most often after a restart of the server. docs/HOW_IT_WORKS.md, part 8, has the details.
- Settings, vaults, and what is in them, are not changed.

## v1.1.0 - 2026-12-27

- Stones in 25 towns instead of only in Holtburg, each a few steps from the blue Bind Stone. The places were found with the server's own physics (level, nothing within 4 m) and then looked at in the game.
- New command `/vaultstone towns` adds them to an existing Settings.json. Stones that are already there stay as they are.
- Corrected: on a busy server, a pack in a vault could look empty when the vault was opened for the first time after a restart, and showed its contents a moment later. Nothing was lost. The vault now waits until every pack has its contents.
- Vaults, and what is in them, are not changed.

## v1.0.0 - 2026-12-27

First release.

- Red Vault Stones, one vault for each account, shared by all its characters
- `/vaultstone list | here | remove`
- Settings.json: size of the vaults, color, places

### Corrected before the release

These were in the first test version. They are listed because others who write mods for ACE may run into the same.

- **The window did not open.** The stone opened a hidden chest, and the server considered it open, but the game only shows the contents of the very thing that the player used. Now the vault itself is the stone. The simulated players of the automatic test could not notice this; only the real game did.
- **The stone was gone after 5 minutes.** ACE clears away what lies around, and a thing made by a mod counts as that unless its `TimeToRot` is -1. The vault had the same problem, and there everything in it would have been deleted.
