# How Vault Stone works, and why it is made like that

For people who want to write a mod for ACEmulator, or change this one. The source has the details; this is the overview.

## Some words first

| Word | Meaning |
|---|---|
| **weenie** | the template of a thing. A set of numbered properties: name, model, size, ... |
| **world object** | a thing in the world, made from a weenie. In the code: `WorldObject` and the classes derived from it (`Player`, `Chest`, ...) |
| **guid** | the number of one world object. Game and server talk about things by this number |
| **biota** | the record of a world object in the database |
| **shard database** | what belongs to the players of a server. The **world database** has the weenies |
| **landblock** | a square of the world, 192 x 192 meters. The server only keeps those in memory where somebody is |
| **Harmony** | a library that changes methods of a running .NET program. ACE's mods use it |

## The idea

```
        what is in the world at the stone                      who gets to see it

        Stone      only a place: not drawn, can't be selected  everybody (nobody notices it)
        VaultBox   vault of account 1, looks like a red stone  only players of account 1
        VaultBox   vault of account 2, looks like a red stone  only players of account 2
```

All in the same spot. Each player sees one red stone, and it is their own.

### Why not one stone that opens the right chest?

That was the first version. The server did everything right, and the player saw nothing.

When a player uses a container, the game remembers its guid. When the server then sends "these things are in container X", the game compares (`ClientUISystem::OnViewContents`, address 0x00565870 in the client of September 2013). If X is not the thing that the player used, it stores the list but opens no window, and gives no message. So the thing that the player clicks **must be** the container.

## What happens, step by step

1. **The server starts.** ACE makes a `Mod` and calls `Initialize`. The settings are read and the four patches are put in place.
2. **Somebody comes near Holtburg.** ACE loads the landblock. The patch `LandblockLoaded` runs at the end of that and puts a `Stone` there.
3. **Every second** the stone looks which players are near (`Stone.Look`). For each it asks for the vault of the account (`Vaults.Get`).
4. **First time:** the vault is read from the database on another thread, or made if the account has none. The stone doesn't wait; the next looks will find it ready.
5. **The vault is put into the world** at the stone. ACE wants to tell all players in sight about it. The patch `OnlyYourOwn` lets that message through only for the owner.
6. **The player uses the stone.** From here on it is an ordinary chest for ACE. `CheckUseRequirements` makes sure once more that it is the right account.
7. **The window is closed,** by the player, by walking away or by logging out. `FinishClose` saves the vault and the player.
8. **Nobody of the account is near any more.** The vault leaves the world, but stays in memory.

## The parts where things can go wrong

Things that players own must never get lost or doubled. These are the places to be careful with when you change something.

### 1. ACE clears things away (`Weenies.Copy`)
Whatever is in the world with a number of its own and isn't part of the world database counts as something that was dropped. After 5 minutes it is deleted, from the database too. `TimeToRot = -1` switches that off. A test that takes less than 5 minutes doesn't notice when it is missing.

### 2. One copy in memory, read once (`Vaults`)
A vault is read once and kept until the server stops. If it were read again each time, it could be read before the last change was written, and a thing would be back that somebody had just taken out.

### 3. No vault instead of an empty one (`Vaults.Fail`)
If reading fails, the player sees no stone and gets a message. An empty vault would look as if everything were gone, and with the next save it would be.

### 4. Packs arrive late (`Vaults.Fill`)
ACE reads the contents of packs by itself, later than the vault. The vault is only shown when those are there too. Each pack says so itself (`InventoryLoaded`), so the mod looks again every 50 ms until all of them do. Up to v1.0.0 it relied on the database answering in order instead. That was nearly always right, and on a busy server sometimes not: the pack looked empty for a moment. The automatic test found it only when the computer had a lot of other work to do.

### 5. Save both sides (`VaultBox.FinishClose`)
Moving a thing changes the vault, the thing and the player. ACE saves the thing right away, but the player only now and then. Saving the player when the vault is closed keeps the time short in which a crash could hurt.

### 6. A place that doesn't exist (`VaultBox.Parking`)
ACE can delete things in the database that have no owner and no place (`PurgeOrphanedBiotas`). So the vault needs a place there. But if it were the real one, ACE would load it by itself, as an ordinary chest, next to ours. Landblock 0xFFFF solves both: it is a place, and nobody can go there.

### 7. The right thread (`EnqueueAction`)
Landblocks can run on different threads. Only the thread of a landblock may change what is in it. That is why placing and removing is put into the landblock's queue instead of being done at once, and why the vault makes the way from one town to another in two steps: leave there, then appear here.

### 8. Many things in the same spot (`Weenies.Box`)
Solid things push each other away. So in the server the vaults and the invisible `Stone` are "ethereal": things pass through them. A player should bump into the stone all the same, so the message that shows the vault to its owner says "solid" (`SolidForItsOwner`). Their game knows no other solid thing in that spot.

Up to v1.1.0 the invisible `Stone` was solid and the vault ethereal. That looked right most of the time. But the game client looks for a free spot for every new thing, ethereal or not. If it heard of the solid `Stone` first, it drew the vault 2.4 m beside it. The server knew nothing of that: it found the player close enough and opened the vault, and one second later the client found the player too far away and closed it. The player saw a double click that did nothing.

A trap on the way: ACE keeps "ethereal" twice, as a bit of `PhysicsState` and as a property of its own (`PropertyBool.Ethereal`). If a weenie has both, the property wins, and both of our models have one that says no.

## The four changes to ACE

| Patch | Method | Why |
|---|---|---|
| `LandblockLoaded` | `Landblock.SpawnDynamicShardObjects`, after it | to place the stones each time a landblock is loaded |
| `StonesAreNotSaved` | `WorldObject.IsDynamicThatShouldPersistToShard`, after it | the stones come from Settings.json; saved ones would be there twice |
| `OnlyYourOwn` | `Player.TrackObject`, before it | each player only gets their own vault |
| `SolidForItsOwner` | `WorldObject.SerializePhysicsData`, around it | the vault is ethereal in the server, but the player's game is told that it is solid |

If a new version of ACE renames one of these methods, Harmony reports it when the mod is loaded.

## How the red color is made

The crystal's pictures have 256 colors that are looked up in a palette, a table in the game's files. The Bind Stone uses palette 0x04001888 and is blue. Vault Stone names 0x0400196A instead (`VaultBox.CalculateObjDesc`), a table with reds. Any palette of the game can be tried with `StonePalette` in Settings.json.

## Ideas for your own first change

- Another color for each town: move `StonePalette` into `StonePlace`.
- A message when the vault is opened: `VaultBox.ActOnUse`, with `player.Session.Network.EnqueueSend(new GameMessageSystemChat(...))`, as in `Stone.Bring`.
- A vault for an allegiance instead of an account: what would `BelongsTo` have to ask? And what if two people use it at once?

## Testing

`test/run.sh` starts a test server three times, lets simulated players do everything that a player can do, and kills the server in between, once with a vault open. It deletes all characters of that server. **Never run it on the server you play on.**

It can't see what the game shows. After every change that a player would notice, look at it with the game too.
