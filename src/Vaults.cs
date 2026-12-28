// VaultStone - a mod for the ACEmulator server (Asheron's Call)
// Copyright (c) 2026 Edward Teach Computing
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Vaults.cs - finds the vault of an account and reads it from the database, once.
//
// ACE has three databases: "auth" (accounts), "world" (templates, the same for every server) and "shard" (what belongs to the
// players of this server). A record of a thing in the shard database is called a "biota". The vaults are ordinary biotas there, so
// ACE's own backup, transfer and clean-up tools treat them like any other chest.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using ACE.Database;
using ACE.Database.Models.Shard;
using ACE.Entity;
using ACE.Server.Entity.Actions;
using ACE.Server.Managers;
using ACE.Server.WorldObjects;

namespace VaultStone;

/// <summary>How far the reading of a vault has got.</summary>
public enum VaultState
{
    /// <summary>The database is still busy.</summary>
    Loading,

    /// <summary><see cref="Vault.Box"/> is there, with everything in it.</summary>
    Ready,

    /// <summary>Something went wrong. It is tried again after a while.</summary>
    Failed
}

/// <summary>What we know about the vault of one account.</summary>
public class Vault
{
    /// <summary>Set last, after <see cref="Box"/>. "volatile" makes sure that other threads see the two in that order.</summary>
    public volatile VaultState State = VaultState.Loading;

    /// <summary>The vault itself, once <see cref="State"/> is Ready.</summary>
    public volatile VaultBox Box;

    /// <summary>The player has already been told that it failed.</summary>
    public bool Told;

    /// <summary>Failed: not before this time (UTC) again.</summary>
    public DateTime RetryAt;
}

/// <summary>
/// All vaults that were needed since the server started.
/// </summary>
/// <remarks>
/// The rule here: if anything goes wrong while reading, the player gets <b>no</b> vault. An empty one must never take the place of a
/// full one, because the next save would make that permanent.
/// </remarks>
internal static class Vaults
{
    /// <summary>Minutes until a vault that could not be read is tried again.</summary>
    private const double RetryMinutes = 5;

    /// <summary>Seconds that the contents of the packs in a vault may take to arrive.</summary>
    private const double PackSeconds = 60;

    /// <summary>Protects the two tables below.</summary>
    private static readonly object Lock = new();

    /// <summary>Account number -> its vault.</summary>
    private static readonly Dictionary<uint, Vault> Known = new();

    /// <summary>Account number -> number of its vault in the database. Null until the first vault is needed.</summary>
    private static Dictionary<uint, uint> guids;

    /// <summary>The vault of an account. Never waits: the first call starts the reading, and <see cref="Vault.State"/> tells when it is done.</summary>
    public static Vault Get(uint account)
    {
        lock (Lock)
        {
            if (Known.TryGetValue(account, out var vault) && (vault.State != VaultState.Failed || DateTime.UtcNow < vault.RetryAt))
                return vault;

            Known[account] = vault = new Vault();
            var started = vault;
            Task.Run(() => Load(account, started));        // the caller is a thread that runs the world; a slow database must not stop it
            return vault;
        }
    }

    /// <summary>All vaults that are in memory. A copy of the list, so that it can be used without the lock.</summary>
    public static List<VaultBox> All()
    {
        lock (Lock)
            return Known.Values.Select(v => v.Box).Where(b => b != null).ToList();
    }

    /// <summary>Step 1: find the vault, or make a new one.</summary>
    private static void Load(uint account, Vault vault)
    {
        try
        {
            uint guid;
            bool exists;
            lock (Lock)
            {
                // One question to the database for all accounts, the first time only.
                guids ??= DatabaseManager.Shard.BaseDatabase.GetBiotasByWcid(Weenies.BoxClass)
                    .ToDictionary(b => (uint)b.BiotaPropertiesInt64.Single(p => p.Type == (ushort)VaultBox.AccountProperty).Value, b => b.Id);
                exists = guids.TryGetValue(account, out guid);
                if (!exists)
                    guids[account] = guid = GuidManager.NewDynamicGuid().Full;
            }

            var box = new VaultBox(Weenies.Box(Mod.Settings), new ObjectGuid(guid), account);
            if (exists)
                DatabaseManager.Shard.GetInventoryInParallel(guid, false, items => Fill(vault, box, account, items));
            else
            {
                // Save it empty, before anything goes in. Things are saved with the number of the container that they are in, and that
                // container has to exist when the server is started after a crash.
                box.SaveBiotaToDatabase();
                Finish(vault, box, account, true);
            }
        }
        catch (Exception e)
        {
            Fail(vault, account, e);
        }
    }

    /// <summary>Step 2: the database has answered; put the things in.</summary>
    private static void Fill(Vault vault, VaultBox box, uint account, List<Biota> items)
    {
        try
        {
            box.Fill(items);

            if (!box.Inventory.Values.OfType<Container>().Any())
            {
                Finish(vault, box, account, false);
                return;
            }

            // CRITICAL. A pack in the vault asks the database for its own contents, and they arrive a moment later. If the vault were
            // shown before that, the pack would look empty.
            WaitForPacks(vault, box, account, DateTime.UtcNow.AddSeconds(PackSeconds));
        }
        catch (Exception e)
        {
            Fail(vault, account, e);
        }
    }

    /// <summary>
    /// Step 2b: look on the world's thread, where the packs are filled, whether all have their contents; if not, look again soon.
    /// </summary>
    private static void WaitForPacks(Vault vault, VaultBox box, uint account, DateTime until) => WorldManager.EnqueueAction(new ActionEventDelegate(() =>
    {
        if (box.Inventory.Values.OfType<Container>().All(pack => pack.InventoryLoaded))
            Finish(vault, box, account, false);
        else if (DateTime.UtcNow > until)
            Fail(vault, account, new TimeoutException($"the contents of a pack did not arrive within {PackSeconds} seconds"));
        else
            Task.Delay(50).ContinueWith(_ => WaitForPacks(vault, box, account, until));
    }));

    /// <summary>Step 3: ready to be shown.</summary>
    private static void Finish(Vault vault, VaultBox box, uint account, bool made)
    {
        vault.Box = box;
        vault.State = VaultState.Ready;                    // after Box, see there
        Mod.Info($"vault of account {account} (0x{box.Guid.Full:X8}) {(made ? "made" : $"loaded, {box.Inventory.Count} items")}");
    }

    /// <summary>Instead of step 2 or 3 when something went wrong.</summary>
    private static void Fail(Vault vault, uint account, Exception e)
    {
        Mod.Error($"vault of account {account} could not be loaded and stays closed: {e}");
        vault.RetryAt = DateTime.UtcNow.AddMinutes(RetryMinutes);
        vault.State = VaultState.Failed;
    }
}
