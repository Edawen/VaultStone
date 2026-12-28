// VaultStone - a mod for the ACEmulator server (Asheron's Call)
// Copyright (c) 2026 Edward Teach Computing
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Stone.cs - the place in town where the vaults appear.

using System;
using System.Collections.Generic;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Models;
using ACE.Server.Entity.Actions;
using ACE.Server.Network.GameMessages.Messages;
using ACE.Server.WorldObjects;

namespace VaultStone;

/// <summary>
/// The place of a stone. Players bump into it but don't see it. What they see and use is the vault of their own account
/// (<see cref="VaultBox"/>), which this puts here as long as somebody of that account is near.
/// </summary>
/// <remarks>
/// Why not one stone for everybody that opens the right chest? Because the game doesn't allow it. When a player uses a container, the
/// game client remembers its number, and when the server sends the contents of a container, the client compares
/// (<c>ClientUISystem::OnViewContents</c>, 0x00565870 in the 2013 client). A different number is ignored without a message: the
/// server thinks that the chest is open, and the player sees nothing.
/// </remarks>
public class Stone : WorldObject
{
    /// <summary>Seconds between two looks at who is near.</summary>
    private const double LookEvery = 1;

    /// <summary>Meters. Farther away than a player can see the stone.</summary>
    private const float Near = 200;

    /// <summary>Makes the stone; <see cref="Mod"/> puts it into the world and then calls <see cref="Watch"/>.</summary>
    public Stone(Weenie weenie, ObjectGuid guid) : base(weenie, guid) { }

    /// <summary>
    /// Looks who is near, and makes an appointment for the next look. The chain of appointments ends by itself when the stone is gone
    /// or its landblock was unloaded.
    /// </summary>
    /// <remarks>
    /// An <see cref="ActionChain"/> is ACE's way to do something later: the action runs on the thread of the landblock, not on a timer
    /// thread, so it may touch the world without a lock.
    /// </remarks>
    public void Watch()
    {
        if (IsDestroyed || CurrentLandblock == null)
            return;

        try
        {
            Look();
        }
        catch (Exception e)
        {
            Mod.Error($"the stone at {Location?.ToLOCString()} had a problem: {e}");
        }

        var chain = new ActionChain();
        chain.AddDelaySeconds(LookEvery);
        chain.AddAction(this, Watch);
        chain.EnqueueChain();
    }

    /// <summary>Brings the vaults of the accounts that have somebody here, and sends away those that have nobody here any more.</summary>
    private void Look()
    {
        var here = new HashSet<uint>();                    // accounts

        // "Known" are the players whose game knows of this stone. It takes 25 seconds until ACE forgets somebody who left, so the
        // distance is checked as well.
        foreach (var player in PhysicsObj.ObjMaint.GetKnownPlayersValuesAsPlayer())
        {
            if (player.Session == null || player.CurrentLandblock == null || player.IsLoggingOut)
                continue;
            if (player.Location.DistanceTo(Location) > Near || !Mod.IsNearest(this, player))
                continue;

            here.Add(player.Session.AccountId);
            Bring(player, Vaults.Get(player.Session.AccountId));
        }

        foreach (var box in Vaults.All())
            if (box.Host == this && box.CurrentLandblock != null && !here.Contains(box.Account))
                box.Leave();
    }

    /// <summary>One step toward "the vault of this player stands here". What isn't possible yet happens with one of the next looks.</summary>
    private void Bring(Player player, Vault vault)
    {
        switch (vault.State)
        {
            case VaultState.Loading:
                return;

            case VaultState.Failed:
                if (!vault.Told)
                {
                    vault.Told = true;
                    player.Session.Network.EnqueueSend(new GameMessageSystemChat(
                        "Your Vault Stone can't be shown right now. Nothing in it is lost; please tell the server's admin.", ChatMessageType.Broadcast));
                }
                return;
        }

        var box = vault.Box;
        if (box.CurrentLandblock == null)
            Put(box);
        else if (box.Host != this)
            box.Leave();                                   // it is still at the stone of another town
    }

    /// <summary>Puts a vault into the world, in the same spot as this stone.</summary>
    private void Put(VaultBox box)
    {
        box.IsOpen = false;                                // it can be left over as "open" if its landblock was unloaded
        box.Viewer = 0;
        box.Location = new Position(Location);             // a copy: two things must never share one Position object
        box.Host = this;
        if (!CurrentLandblock.AddWorldObject(box))
            Mod.Error($"a vault could not be put at {Location.ToLOCString()}");
    }

    /// <summary>Takes the stone away, together with the vaults that stand here.</summary>
    public void Retire()
    {
        foreach (var box in Vaults.All())
            if (box.Host == this)
                box.Leave();
        Destroy();
    }
}
