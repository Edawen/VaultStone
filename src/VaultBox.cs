// VaultStone - a mod for the ACEmulator server (Asheron's Call)
// Copyright (c) 2026 Edward Teach Computing
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// VaultBox.cs - the vault of one account.

using System;
using System.Collections.Generic;
using System.Linq;

using ACE.Database;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Entity.Models;
using ACE.Server.Entity;
using ACE.Server.Entity.Actions;
using ACE.Server.WorldObjects;

using Biota = ACE.Database.Models.Shard.Biota;

namespace VaultStone;

/// <summary>
/// The vault of one account: a chest that looks like a red Bind Stone. It is in the world as long as somebody of the account is near a
/// stone, and only they get to see it. Moving things in and out is done by ACE's own code for chests (<see cref="Container"/>), the
/// same that a house's storage chest uses.
/// </summary>
/// <remarks>
/// It is read from the database once and then stays in memory until the server stops, also while nobody is near. So there is never a
/// second copy, and never one that was read before the last change was written. Both would double or lose things.
/// </remarks>
public class VaultBox : Storage
{
    /// <summary>Where the account's number is stored with the vault. ACE uses 9000 to 9003 for its own additions; 9101 is free.</summary>
    public const PropertyInt64 AccountProperty = (PropertyInt64)9101;

    /// <summary>
    /// Where the database says that the vault is: landblock 0xFFFF, which nobody can enter. It can't be the real place, or ACE would
    /// bring it back by itself, as an ordinary chest, whenever that landblock is loaded. It can't be left out either: a thing without
    /// an owner and without a place is an orphan, and ACE's <c>PurgeOrphanedBiotas</c> deletes orphans with everything in them.
    /// </summary>
    private static readonly Position Parking = new(0xFFFF0001, 1, 1, 1, 0, 0, 0, 1);

    /// <summary>The account it belongs to.</summary>
    public uint Account { get; }

    /// <summary>The stone it stands at, or stood at last.</summary>
    public Stone Host { get; set; }

    /// <summary>Makes a vault with nothing in it. <see cref="Vaults"/> then puts in what the database has.</summary>
    public VaultBox(Weenie weenie, ObjectGuid guid, uint account) : base(weenie, guid)
    {
        SetProperty(AccountProperty, account);
        Account = account;
        BumpVelocity = false;                              // Storage gives chests a small push so that they fall to the ground; not a stone
        CurrentMotionState = null;                         // and chests start with "lid closed"; this has no lid
    }

    /// <summary>Puts the things from the database into the vault, each in its old place.</summary>
    public void Fill(List<Biota> items) => SortBiotasIntoInventory(items);

    /// <summary>
    /// How it looks: the Bind Stone's crystal with another palette. The model has pictures with 256 colors taken from a palette, so
    /// naming another palette is all it takes to get another color. The game's files already have it, so no player needs new files.
    /// </summary>
    public override ACE.Entity.ObjDesc CalculateObjDesc()
    {
        var desc = base.CalculateObjDesc();
        if (Mod.Settings.StonePalette != 0)
            foreach (var part in desc.SubPalettes)
                part.SubPaletteId = Mod.Settings.StonePalette;
        return desc;
    }

    /// <summary>Is that a player of the account that owns this vault?</summary>
    public bool BelongsTo(WorldObject who) => who is Player player && player.Session?.AccountId == Account;

    /// <summary>
    /// Who may use it. Other players don't see the vault, but a changed game could still ask for it by number, so this is the lock that
    /// counts. It replaces the check of house chests, which looks for a house.
    /// </summary>
    public override ActivationResult CheckUseRequirements(WorldObject activator) => new(BelongsTo(activator));

    /// <summary>The player used the stone and is close enough: open the vault, or close it if it is open.</summary>
    public override void ActOnUse(WorldObject activator)
    {
        if (!BelongsTo(activator))
            return;
        var player = (Player)activator;

        if (IsOpen)
        {
            // Open for somebody else: a character of the same account that is gone. An account can only be logged in once.
            var mine = Viewer == player.Guid.Full;
            Close(mine ? player : null);
            if (mine)
                return;
        }

        // The game shows one container at a time. If a corpse or chest nearby is still open for this player, close that first.
        if (player.LastOpenedContainerId != ObjectGuid.Invalid
            && player.LastOpenedContainerId != Guid
            && CurrentLandblock?.GetObject(player.LastOpenedContainerId) is Container last
            && last.IsOpen
            && last.Viewer == player.Guid.Full)
            last.Close(player);

        Open(player);
    }

    /// <summary>No lid, so there is nothing to wait for when it opens.</summary>
    protected override float DoOnOpenMotionChanges() => 0;

    /// <summary>No lid, so there is nothing to wait for when it closes.</summary>
    protected override float DoOnCloseMotionChanges() => 0;

    /// <summary>
    /// Writes the vault itself (not the things in it) to the database, with <see cref="Parking"/> as its place. ACE calls this too,
    /// whenever something is put in or taken out. In memory the vault keeps its real place: <c>Location</c> comes from a cache, and
    /// only the record for the database is changed here.
    /// </summary>
    /// <param name="enqueueSave">false = only prepare the record; ACE then writes it together with others</param>
    public override void SaveBiotaToDatabase(bool enqueueSave = true)
    {
        Biota.SetPosition(PositionType.Location, Parking, BiotaDatabaseLock);
        LastRequestedDatabaseSave = DateTime.UtcNow;
        ChangesDetected = false;
        if (enqueueSave)
            DatabaseManager.Shard.SaveBiota(Biota, BiotaDatabaseLock, ok =>
            {
                if (!ok)
                    Mod.Error($"vault 0x{Guid.Full:X8} could not be saved");
            });
    }

    /// <summary>
    /// The last step of closing. Also happens when the player walks away or logs out. Saves the vault <b>and</b> the player: a thing
    /// that was moved has changed on both sides, and if only one of them were saved before a crash, it would be there twice or not at all.
    /// </summary>
    public override void FinishClose(Player player)
    {
        player ??= CurrentLandblock?.GetObject(Viewer) as Player;      // look first: base.FinishClose clears Viewer
        base.FinishClose(player);
        SaveContents();
        player?.SavePlayerToDatabase();
    }

    /// <summary>Saves what has changed: things in the vault, things in packs in the vault, and the vault itself.</summary>
    private void SaveContents()
    {
        var inPacks = Inventory.Values.OfType<Container>().SelectMany(pack => pack.Inventory.Values);
        foreach (var item in Inventory.Values.Concat(inPacks).ToList())
            if (item.ChangesDetected)
                item.SaveBiotaToDatabase();
        SaveBiotaToDatabase();
    }

    /// <summary>
    /// Closes the vault if need be and takes it out of the world. It stays in memory. The caller may be on another thread (a stone in
    /// another town), so this only puts the work into the queue of the landblock where the vault is.
    /// </summary>
    public void Leave() => CurrentLandblock?.EnqueueAction(new ActionEventDelegate(() =>
    {
        if (CurrentLandblock == null)                      // somebody else was faster
            return;
        if (IsOpen)
            Close(null);
        LeaveWorld();
    }));

    /// <summary>Takes it out of the world. Not <c>Destroy()</c>: that would delete it from the database.</summary>
    private void LeaveWorld()
    {
        CurrentLandblock?.RemoveWorldObject(Guid, false, false, false);
        PhysicsObj = null;                                 // its body in the old landblock; the next AddWorldObject makes a new one
    }
}
