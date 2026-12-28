// VaultStone - a mod for the ACEmulator server (Asheron's Call)
// Copyright (c) 2026 Edward Teach Computing
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// VaultTest.cs - an automatic test, itself a mod: it plays with the vaults inside a running ACE server.
//
//   !!! ONLY FOR A TEST SERVER. It makes accounts and characters, and run.sh deletes all characters and things of the server. !!!
//
// The environment variable PHASE says which part runs (see run.sh; the server is killed the hard way after each one):
//   1  everything a player can do; at the end the vault is still open, and the server is killed
//   2  is everything still there? more work, then killed again
//   3  is everything still there? then fill the vault up
//   nothing: the mod does nothing at all
//
// The players are real Player objects with a real Session, but nobody listens at the other end of the connection. So this finds
// mistakes in the server, not in what the game shows. (An early version passed all of this and still showed no window.)
// How it looks in the game has to be tried with the game.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Threading;

using ACE.Database;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Entity.Models;
using ACE.Server.Entity;
using ACE.Server.Entity.Actions;
using ACE.Server.Factories;
using ACE.Server.Managers;
using ACE.Server.Mods;
using ACE.Server.Network;
using ACE.Server.Network.Enum;
using ACE.Server.WorldObjects;

using HarmonyLib;

namespace VaultTest;

public class Mod : IHarmonyMod
{
    // Things from the world database that the test plays with.
    private const uint Sword = 351, Coins = 273, Pack = 136, Bread = 259, Potion = 377;

    private const uint Holtburg = 0xA9B40032;              // where Settings.json puts the first stone

    private static readonly string Phase = Environment.GetEnvironmentVariable("PHASE") ?? "";
    private static int failures;
    private static Position stonePosition;

    public void Initialize()
    {
        if (Phase != "")
            new Thread(Run) { IsBackground = true }.Start();
    }

    public void Dispose() { }

    // ---------------------------------------------------------------------------------------------------------------- tools

    private static void Print(string text) => Console.WriteLine("TEST " + text);

    private static void Check(bool ok, string what)
    {
        if (!ok)
            ++failures;
        Print((ok ? "ok    " : "FAIL  ") + what);
    }

    /// <summary>Runs something on the thread that runs the world and waits for the result. Nothing else may touch the world.</summary>
    private static T World<T>(Func<T> work)
    {
        T result = default;
        Exception error = null;
        using var done = new ManualResetEventSlim();
        WorldManager.EnqueueAction(new ActionEventDelegate(() =>
        {
            try { result = work(); }
            catch (Exception e) { error = e; }
            done.Set();
        }));
        if (!done.Wait(20000))
            throw new Exception("the world's thread hangs");
        if (error != null)
            throw new Exception("on the world's thread", error);
        return result;
    }

    private static void World(Action work) => World(() => { work(); return 0; });

    /// <summary>Waits until something is true. Most actions of a player take a moment: turning, walking, the animation of picking up.</summary>
    private static bool Wait(Func<bool> condition, double seconds = 15)
    {
        for (var start = DateTime.UtcNow; (DateTime.UtcNow - start).TotalSeconds < seconds; Thread.Sleep(50))
            if (World(condition))
                return true;
        return false;
    }

    /// <summary>A place next to the stone, some meters to the east of it.</summary>
    private static Position NextToStone(float east = 1.5f)
    {
        var p = stonePosition;
        return new Position(p.Cell, p.PositionX + east, p.PositionY, p.PositionZ + 0.1f, 0, 0, 0, 1);
    }

    private static uint Account(string name)
    {
        var account = DatabaseManager.Authentication.GetAccountByName(name)
                      ?? DatabaseManager.Authentication.CreateAccount(name, "x", AccessLevel.Player, IPAddress.Loopback);
        return account.AccountId;
    }

    /// <summary>Makes a character next to the stone and stores it.</summary>
    private static void MakeCharacter(string name, uint account)
    {
        Player player = null;
        var saved = new ManualResetEventSlim();
        World(() =>
        {
            player = PlayerFactoryEx.Create275HeavyWeapons(DatabaseManager.World.GetCachedWeenie("human"), GuidManager.NewPlayerGuid(), account, name);
            player.Location = NextToStone();
            player.Sanctuary = new Position(player.Location);
            player.Instantiation = new Position(player.Location);

            var things = new Collection<(Biota, ReaderWriterLockSlim)>();
            foreach (var thing in player.GetAllPossessions())
                things.Add((thing.Biota, thing.BiotaDatabaseLock));
            DatabaseManager.Shard.AddCharacterInParallel(player.Biota, player.BiotaDatabaseLock, things, player.Character, player.CharacterDatabaseLock, ok =>
            {
                if (!ok)
                    Print("the character could not be stored");
                saved.Set();
            });
        });
        saved.Wait();
        World(() => PlayerManager.AddOfflinePlayer(player));
    }

    /// <summary>Logs a character in, as if a game had connected.</summary>
    private static Session Login(uint account, string accountName, string name)
    {
        var listener = new ConnectionListener(IPAddress.Loopback, 0);
        listener.Start();
        var session = new Session(listener, new IPEndPoint(IPAddress.Loopback, 45999), 1, 1);
        session.SetAccount(account, accountName, AccessLevel.Player);
        session.State = SessionState.WorldConnected;

        ACE.Database.Models.Shard.Character character = null;
        var found = new ManualResetEventSlim();
        DatabaseManager.Shard.GetCharacters(account, false, all =>
        {
            character = all.Single(c => c.Name == name);
            found.Set();
        });
        found.Wait();

        World(() => WorldManager.PlayerEnterWorld(session, character));
        if (!Wait(() => session.Player?.CurrentLandblock != null))
            throw new Exception("login failed: " + name);
        World(() =>                                        // what the game reports when its loading screen ends
        {
            session.Player.OnTeleportComplete();
            session.Player.FirstEnterWorldDone = true;
        });
        Thread.Sleep(500);
        return session;
    }

    private static void Logout(Session s)
    {
        var guid = s.Player.Guid;
        World(() => s.LogOffPlayer());
        Check(Wait(() => PlayerManager.GetOnlinePlayer(guid) == null, 30), "logged out " + s.Player.Name);
    }

    private static void Teleport(Session s, Position to)
    {
        World(() => s.Player.Teleport(to));
        Thread.Sleep(1500);
        World(() => s.Player.OnTeleportComplete());
        Thread.Sleep(1000);
    }

    /// <summary>The vault of the player's account, if it is in the player's landblock.</summary>
    private static Container Vault(Session s) => s.Player.CurrentLandblock.GetAllWorldObjectsForDiagnostics()
        .FirstOrDefault(o => o.GetType().Name == "VaultBox" && o.GetProperty((PropertyInt64)9101) == s.AccountId) as Container;

    /// <summary>The player double-clicks the stone.</summary>
    private static Container Open(Session s)
    {
        Wait(() => Vault(s) != null, 10);                  // it takes up to a second until the stone has seen the player
        var vault = World(() => Vault(s));
        World(() => s.Player.HandleActionUseItem(vault.Guid.Full));
        Check(Wait(() => vault.IsOpen && vault.Viewer == s.Player.Guid.Full && s.Player.LastOpenedContainerId == vault.Guid)
              && vault.Name == "Vault Stone" && !vault.IsDecayable(), $"{s.Player.Name} opened the vault");
        return vault;
    }

    /// <summary>The player closes the window.</summary>
    private static void Close(Session s, Container vault)
    {
        World(() => s.Player.HandleActionNoLongerViewingContents(vault.Guid.Full));
        Check(Wait(() => !vault.IsOpen && vault.Viewer == 0), $"{s.Player.Name} closed the vault");
    }

    /// <summary>The player drags a thing into a container. True if it arrives there.</summary>
    private static bool Drag(Session s, WorldObject thing, Container to, double seconds = 8)
    {
        Wait(() => !s.Player.IsBusy);
        World(() => s.Player.HandleActionPutItemInContainer(thing.Guid.Full, to.Guid.Full));
        return Wait(() => to.Inventory.ContainsKey(thing.Guid), seconds);
    }

    /// <summary>Makes a thing and puts it into the player's backpack.</summary>
    private static WorldObject Give(Session s, uint weenie, int count = 1, Action<WorldObject> change = null) => World(() =>
    {
        var thing = WorldObjectFactory.CreateNewWorldObject(weenie);
        if (count > 1)
            thing.SetStackSize(count);
        change?.Invoke(thing);
        if (!s.Player.TryCreateInInventoryWithNetworking(thing))
            throw new Exception("could not give a thing");
        return thing;
    });

    private static bool Has(Session s, WorldObject thing) => World(() => s.Player.HasInventoryItem(thing.Guid));

    private static int Count(Container c) => World(() => c.Inventory.Count);

    // ---------------------------------------------------------------------------------------------------------------- the test

    private static void Run()
    {
        try
        {
            while (WorldManager.WorldStatus != WorldManager.WorldStatusState.Open)
                Thread.Sleep(200);
            Thread.Sleep(1000);

            var town = LandblockManager.GetLandblock(new LandblockId(Holtburg), true, true);
            WorldObject stone = null;
            Check(Wait(() => (stone = town.GetAllWorldObjectsForDiagnostics().FirstOrDefault(o => o.GetType().Name == "Stone")) != null, 30), "stone placed");
            stonePosition = new Position(stone.Location);
            Check(World(() => town.GetAllWorldObjectsForDiagnostics().Count(o => o.WeenieClassId is 8800001 or 8800002)) == 1, "exactly one stone, no vault lying around");
            Check(!stone.IsDecayable(), "the stone is not cleared away after 5 minutes");

            uint one = Account("vone"), two = Account("vtwo");
            switch (Phase)
            {
                case "1": Phase1(one, two); break;
                case "2": Phase2(one); break;
                case "3": Phase3(one); break;
            }
        }
        catch (Exception e)
        {
            ++failures;
            Print("EXCEPTION " + e);
        }
        Print($"DONE failures={failures}");                // run.sh waits for this line
    }

    /// <summary>Everything a player can do, and some things that must not work.</summary>
    private static void Phase1(uint one, uint two)
    {
        MakeCharacter("Main", one);
        MakeCharacter("Mule", one);
        MakeCharacter("Other", two);
        Thread.Sleep(2500);
        var main = Login(one, "vone", "Main");
        var other = Login(two, "vtwo", "Other");

        var vault = Open(main);
        Check(Count(vault) == 0, "a new vault is empty");

        // Put things in.
        var sword = Give(main, Sword);
        var coins = Give(main, Coins, 1000);
        var pack = (Container)Give(main, Pack);
        var bread = Give(main, Bread);
        var attuned = Give(main, Sword, 1, x => x.SetProperty(PropertyInt.Attuned, 1));
        Check(Drag(main, sword, vault), "sword goes in");
        Check(Drag(main, bread, pack), "bread into the pack");
        Check(Drag(main, pack, vault), "pack with bread goes in");
        Check(!Drag(main, attuned, vault) && Has(main, attuned), "attuned sword is refused and stays with the player");
        World(() => main.Player.HandleActionStackableSplitToContainer(coins.Guid.Full, vault.Guid.Full, 0, 300));
        Check(Wait(() => vault.Inventory.Values.Any(i => i.WeenieClassId == Coins && i.StackSize == 300) && coins.StackSize == 700, 8), "300 of 1000 coins split into the vault");

        // Two accounts at the same stone.
        Check(World(() => Harmony.GetPatchInfo(typeof(Player).GetMethod("TrackObject"))?.Prefixes.Count) == 1, "each player only gets their own stone");
        var othersVault = Open(other);
        Check(othersVault != vault && Count(othersVault) == 0, "another account has its own empty vault at the same time");
        World(() => other.Player.HandleActionUseItem(vault.Guid.Full));
        Thread.Sleep(800);
        Check(World(() => vault.Viewer) == main.Player.Guid.Full, "using somebody else's vault by its number does nothing");
        World(() => other.Player.HandleActionPutItemInContainer(sword.Guid.Full, other.Player.Guid.Full));
        Thread.Sleep(2500);
        Check(World(() => vault.Inventory.ContainsKey(sword.Guid)) && !Has(other, sword), "the other account can't take the sword");
        Close(main, vault);
        Close(other, othersVault);

        // Ways to close it.
        vault = Open(main);
        Check(Count(vault) == 3, "opened again: 3 things");
        World(() => main.Player.HandleActionUseItem(vault.Guid.Full));
        Check(Wait(() => !vault.IsOpen), "using the stone again closes it");
        Open(main);
        Logout(main);
        Check(Wait(() => !vault.IsOpen && vault.CurrentLandblock == null, 40), "logging out closes it and takes it out of the world");

        // The other character of the account.
        var mule = Login(one, "vone", "Mule");
        vault = Open(mule);
        Check(Count(vault) == 3, "Mule sees the same 3 things");
        Check(Drag(mule, sword, mule.Player) && Count(vault) == 2, "Mule takes the sword, 2 are left");
        World(() => mule.Player.Teleport(NextToStone(30)));
        Check(Wait(() => !vault.IsOpen, 20), "walking away closes it");
        Teleport(mule, new Position(0xC6A90009, 30, 10, 200, 0, 0, 0, 1));
        Check(Wait(() => vault.CurrentLandblock == null, 40), "in another town: the vault has left Holtburg");
        Teleport(mule, NextToStone());

        vault = Open(mule);
        Check(Drag(mule, Give(mule, Potion), vault), "Mule adds a potion");
        Check(Drag(mule, bread, mule.Player), "Mule takes the bread out of the pack in the vault");
        Check(Drag(mule, bread, pack), "and puts it back");
        Thread.Sleep(1500);                                // the vault is still open: run.sh kills the server now
    }

    /// <summary>After the first kill, with the vault open.</summary>
    private static void Phase2(uint one)
    {
        var main = Login(one, "vone", "Main");
        var vault = Open(main);
        Check(Count(vault) == 3, "after the crash: coins, pack, potion");
        var pack = World(() => vault.Inventory.Values.OfType<Container>().Single());
        Check(Count(pack) == 1, "the pack still has the bread");
        Check(Drag(main, pack, main.Player) && World(() => main.Player.GetInventoryItemsOfWCID(Bread).Count) >= 1, "pack taken out, with the bread in it");

        var inside = World(() => vault.Inventory.Values.Single(i => i.WeenieClassId == Coins));
        var outside = World(() => main.Player.GetInventoryItemsOfWCID(Coins).First(x => x.StackSize == 700));
        World(() => main.Player.HandleActionStackableMerge(outside.Guid.Full, inside.Guid.Full, 200));
        Check(Wait(() => inside.StackSize == 500 && outside.StackSize == 500, 8), "200 coins merged into the stack in the vault");
        Close(main, vault);

        for (var i = 0; i < 12; ++i)
        {
            Open(main);
            Drag(main, Give(main, Bread), vault);
            Close(main, vault);
        }
        Check(Count(vault) == 14, "12 quick rounds of open, put, close");
        Thread.Sleep(1500);
    }

    /// <summary>After the second kill.</summary>
    private static void Phase3(uint one)
    {
        var main = Login(one, "vone", "Main");
        var vault = Open(main);
        Check(Count(vault) == 14, "after the second crash: 14 things");
        Check(World(() => vault.Inventory.Values.Single(i => i.WeenieClassId == Coins).StackSize) == 500, "500 coins in the vault");
        Check(World(() => main.Player.GetInventoryItemsOfWCID(Coins).Sum(x => x.StackSize ?? 0)) >= 500, "500 coins with the player");

        for (var i = 0; i < 95; ++i)
        {
            var sword = Give(main, Sword);
            if (Drag(main, sword, vault, 4))
                continue;
            Check(Has(main, sword), "the one that doesn't fit stays with the player");
            break;
        }
        Check(Count(vault) == 100, $"full at 100 things ({Count(vault)})");
        Logout(main);
    }
}
