# Changelog

Version numbers are `vMAJOR.MINOR.PATCH`: PATCH for corrections, MINOR for new features, MAJOR when the owner of a server has to do something (for example a changed Settings.json).
The number is in `src/VaultStone.csproj`, `src/Meta.json` and here.

## v1.0.0 - 2026-12-27

First release.

- Red Vault Stones, one vault for each account, shared by all its characters
- `/vaultstone list | here | remove`
- Settings.json: size of the vaults, color, places

### Corrected before the release

These were in the first test version. They are listed because others who write mods for ACE may run into the same.

- **The window did not open.** The stone opened a hidden chest, and the server considered it open, but the game only shows the contents of the very thing that the player used. Now the vault itself is the stone. The simulated players of the automatic test could not notice this; only the real game did.
- **The stone was gone after 5 minutes.** ACE clears away what lies around, and a thing made by a mod counts as that unless its `TimeToRot` is -1. The vault had the same problem, and there everything in it would have been deleted.
