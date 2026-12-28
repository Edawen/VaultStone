# Vault Stone

**v1.1.0** - a mod for the [ACEmulator](https://emulator.ac/) server (Asheron's Call)

A red stone in town. Use it, and a storage window opens that all characters of your account share. One character puts things in, the next one takes them out: no more dropping things on the ground and hoping while you log in with the other character.

- Every stone opens the same vault, in whatever town it stands.
- Every account has its own vault. Players of other accounts can't see it, open it or take from it.
- 100 things and 7 packs by default; packs keep what is in them.
- Players need no new files. The stone is made from things that the 2013 game already has.
- Nothing is written to ACE's world database.

## Install

1. Take `VaultStone.dll` and `Meta.json` (from the release zip, folder `mod/VaultStone`, or build them, see below).
2. Put both into a folder `VaultStone` in the server's mods folder. That is `ModsDirectory` in the server's `Config.js`, for example `D:\ace\mods\VaultStone`.
3. Start the server. The console says

   ```
   [VaultStone] v1.1.0: 25 stone(s), 100 slots for each account
   ```

   and, as soon as somebody comes near Holtburg, `[VaultStone] stone placed in Holtburg`.
4. A stone stands next to the blue Bind Stone in 25 towns: Al-Arqas, Al-Jalima, Arwic, Baishi, Cragstone, Eastham, Glenden Wood, Hebian-to, Holtburg, Khayyaban, Lin, Lytelthorpe, Mayoi, Nanto, Qalabar, Rithwic, Samsur, Sawato, Shoushi, Tou-Tou, Tufa, Uziz, Yanshi, Yaraq and Zaikhal. For other places see the commands below.

**Update:** stop the server, replace the two files, start it. Settings and vaults stay. Coming from v1.0.0, which only had Holtburg, type `/vaultstone towns` once to get the other stones.
**Remove:** stop the server, delete the folder. What is in the vaults stays in the database and is back when the mod is back.

Made for ACE 1.79.4861 (.NET 10). After an update of ACE the mod may need to be built again.

## Use

Double-click the stone (or select it and press R). Drag things in and out. The window closes when you use the stone again, walk away or log out.

Attuned things are refused. That is ACE's own rule for chests.

## Admin commands

| Command | What it does |
|---|---|
| `/vaultstone list` | shows all stones |
| `/vaultstone towns` | adds a stone in each of the 25 towns that has none yet |
| `/vaultstone here Rithwic` | puts a stone called Rithwic where you stand, or moves it there |
| `/vaultstone remove Rithwic` | takes it away; the vaults are not touched |

## Settings.json

Made at the first start, next to the dll. Restart the server after a change.

| Setting | Meaning |
|---|---|
| `ItemSlots` | things in a vault, 1 to 255 (100) |
| `PackSlots` | packs in a vault, 0 to 24 (7) |
| `StonePalette` | color of the crystal: 67115370 (0x0400196A) = red, 0 = blue like the Bind Stone |
| `Stones` | name and place of every stone. `Cell`, `X`, `Y`, `Z` are what `/loc` shows; `Z` = 0 means "on the ground" |

If you make a vault smaller than what is already in it, nothing is lost, but nothing more goes in.

## Build it yourself

You need **the folder of your ACE server** (not the source of ACE), and a development environment, the program that you write, build and examine code in:

**On Windows**

- [Visual Studio 2026 Community](https://visualstudio.microsoft.com/vs/community/), free for one person. In its installer, tick *.NET desktop development*; that brings the .NET 10 SDK along. Visual Studio 2022 is too old for .NET 10.
- or [Visual Studio Code](https://code.visualstudio.com/) with the extension *C# Dev Kit*, and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

**On Linux**

- the .NET 10 SDK: `sudo apt install dotnet-sdk-10.0` (Ubuntu 24.04 and newer), `sudo dnf install dotnet-sdk-10.0` (Fedora), or see [Microsoft's list](https://learn.microsoft.com/dotnet/core/install/linux)
- Visual Studio Code with *C# Dev Kit*, or [Rider](https://www.jetbrains.com/rider/), which is free as long as you don't earn money with it

Only to build the mod as it is, the SDK alone is enough. Type `dotnet --list-sdks` to see whether it is there: one line must begin with *10*.

```
cd src
dotnet build -c Release -p:AceDir=D:\ace\server
```

On Linux, write the folder of your server like this: `-p:AceDir=/home/you/ace/Server`. The dll is the same for both.

The result is in `src\bin\Release`: `VaultStone.dll` and `Meta.json`.

## What is where

| | |
|---|---|
| `src/Mod.cs` | start and stop, placing the stones, the command, the three changes to ACE |
| `src/Stone.cs` | the place in town: looks who is near and brings their vaults |
| `src/VaultBox.cs` | the vault: who may open it, how it is saved |
| `src/Vaults.cs` | finds the vaults in the database and reads them |
| `src/Weenies.cs` | what the two things are made of |
| `src/Settings.cs` | Settings.json |
| `docs/HOW_IT_WORKS.md` | how it works and why it is made like that; **start here to learn from it** |
| `test/` | the automatic test (only for a test server) |
| `CHANGELOG.md` | what changed in which version |

## Known limits

- Tried with the real 2013 game: seeing the stone, opening the vault, putting a sack in, and finding it there with another character. Everything else was tested with simulated players inside a real server, see `test/`.
- Two real players at the same stone at the same time have not been tried yet, only simulated ones.
- Make a backup of the database `ace_shard` before you trust any mod with your best things.

## License

Copyright © 2026 Edward Teach Computing

This program is free software: you can redistribute it and/or modify it under the terms of the GNU Affero General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. See [LICENSE](LICENSE). It is the license of ACEmulator, whose code this mod builds on.

Asheron's Call was made by Turbine, Inc. This project has no connection with Turbine or Warner Bros. and contains none of the game's files.
