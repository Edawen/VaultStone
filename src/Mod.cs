// VaultStone - a mod for the ACEmulator server (Asheron's Call)
// Copyright (c) 2026 Edward Teach Computing
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Mod.cs - the entry point.
//
//   * Mod               started and stopped by ACE's ModManager; puts the stones into the world; the /vaultstone command
//   * LandblockLoaded   Harmony patch: whenever a piece of the world is loaded, its stones are placed
//   * StonesAreNotSaved Harmony patch: the stones come from Settings.json, so ACE must not store them as well
//   * OnlyYourOwn       Harmony patch: a player is only told about the vault of their own account
//   * SolidForItsOwner  Harmony patch: and that it is solid
//
// Harmony changes methods of a running .NET program. A "Postfix" runs after the original method, a "Prefix" before it (and can
// stop the original by returning false). ACE's own files stay as they are.
//
// Read docs/HOW_IT_WORKS.md first if you want to learn from this code.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Server.Command;
using ACE.Server.Entity;
using ACE.Server.Entity.Actions;
using ACE.Server.Managers;
using ACE.Server.Mods;
using ACE.Server.Network;
using ACE.Server.Network.GameMessages.Messages;
using ACE.Server.WorldObjects;

using HarmonyLib;

namespace VaultStone;

/// <summary>
/// The mod itself. ACE looks for a class called <c>Mod</c> that implements <see cref="IHarmonyMod"/>, makes one, and calls
/// <see cref="Initialize"/>. When the mod is switched off (<c>/mod d VaultStone</c>) it calls <see cref="Dispose"/>.
/// </summary>
public class Mod : IHarmonyMod
{
    /// <summary>Name under which Harmony keeps our patches, so that we can remove exactly those again.</summary>
    private const string HarmonyId = "com.edwardteach.vaultstone";

    /// <summary>Added to the height of the ground, so that a stone never starts out a hair below it.</summary>
    private const float AboveGround = 0.005f;

    private readonly Harmony harmony = new(HarmonyId);

    /// <summary>
    /// The stones that are in the world now. Pieces of the world ("landblocks") run on different threads, so every use needs
    /// <c>lock (Placed)</c>.
    /// </summary>
    private static readonly List<Stone> Placed = new();

    /// <summary>What is in Settings.json.</summary>
    public static Settings Settings { get; private set; } = new();

    /// <summary>The version, from <c>&lt;Version&gt;</c> in VaultStone.csproj, for example "v1.0.0".</summary>
    public static string Version => "v" + typeof(Mod).Assembly.GetName().Version?.ToString(3);

    /// <summary>Writes a line to the server's console and log.</summary>
    public static void Info(string text) => ModManager.Log("[VaultStone] " + text);

    /// <summary>Writes an error to the server's console and log.</summary>
    public static void Error(string text) => ModManager.Log("[VaultStone] " + text, ModManager.LogLevel.Error);

    /// <summary>Called by ACE when the mod is switched on, normally while the server starts.</summary>
    public void Initialize()
    {
        Settings = Settings.Load();
        harmony.PatchAll(typeof(Mod).Assembly);            // finds the [HarmonyPatch] classes at the end of this file

        // At the start of the server nothing is loaded yet and the patch LandblockLoaded does the work. This is for the case that
        // the mod is switched on while people are playing.
        foreach (var block in LandblockManager.GetLoadedLandblocks())
            PlaceStones(block);

        Info($"{Version}: {Settings.Stones.Count} stone(s), {Settings.ItemSlots} slots for each account");
    }

    /// <summary>Called by ACE when the mod is switched off. Takes everything of ours out of the world. The vaults stay in the database.</summary>
    public void Dispose()
    {
        lock (Placed)
        {
            foreach (var stone in Placed)
                Remove(stone);
            Placed.Clear();
        }
        harmony.UnpatchAll(HarmonyId);
    }

    /// <summary>
    /// Takes one stone away. It isn't done here and now but put into the queue of the landblock the stone is in: only the thread that
    /// runs a landblock may change what is in it.
    /// </summary>
    private static void Remove(Stone stone) => stone.CurrentLandblock?.EnqueueAction(new ActionEventDelegate(stone.Retire));

    /// <summary>
    /// Is this the closest stone to the player? An account has one vault, and that can only stand in one place. Without this rule two
    /// stones close to each other would keep taking it from one another.
    /// </summary>
    internal static bool IsNearest(Stone stone, Player player)
    {
        lock (Placed)
        {
            var best = Placed
                .Where(s => !s.IsDestroyed && s.CurrentLandblock != null)
                .MinBy(s => s.Location.DistanceTo(player.Location));
            return best == null || best == stone;
        }
    }

    /// <summary>Places the stones that belong into this landblock. The upper 16 bits of a cell number are the number of its landblock.</summary>
    internal static void PlaceStones(Landblock block)
    {
        foreach (var place in Settings.Stones.Where(s => s.CellId >> 16 == block.Id.Landblock))
            block.EnqueueAction(new ActionEventDelegate(() => Place(block, place)));
    }

    /// <summary>Makes one stone and puts it into the world. Runs on the landblock's thread.</summary>
    private static void Place(Landblock block, StonePlace place)
    {
        try
        {
            // Z = 0 in the settings means "on the ground", so ask the terrain how high it is there.
            var z = place.Z != 0
                ? place.Z
                : block.PhysicsLandblock.GetZ(new Vector3(place.X, place.Y, 0)) + AboveGround;

            var stone = new Stone(Weenies.Stone(), GuidManager.NewDynamicGuid())
            {
                Location = new Position(place.CellId, place.X, place.Y, z, 0, 0, place.RotationZ, place.RotationW)
            };

            if (!block.AddWorldObject(stone))
            {
                Error($"the stone in {place.Town} could not be placed at {stone.Location.ToLOCString()}");
                stone.Destroy();
                return;
            }

            lock (Placed)
            {
                Placed.RemoveAll(s => s.IsDestroyed);      // those of landblocks that were unloaded in the meantime
                Placed.Add(stone);
            }
            stone.Watch();
            Info($"stone placed in {place.Town}: {stone.Location.ToLOCString()}");
        }
        catch (Exception e)
        {
            // An error here must not reach ACE: it would stop the thread that runs this part of the world.
            Error($"the stone in {place.Town} could not be placed: {e}");
        }
    }

    /// <summary>
    /// The admin command <c>/vaultstone list | towns | here &lt;name&gt; | remove &lt;name&gt;</c>. ACE finds it by the attribute, because
    /// Meta.json says <c>RegisterCommands</c>.
    /// </summary>
    /// <param name="session">the connection of the player who typed it</param>
    /// <param name="args">the words after the command; the name of a town may have several ("New Holtburg")</param>
    [CommandHandler("vaultstone", AccessLevel.Admin, CommandHandlerFlag.RequiresWorld, 0, "Places and removes Vault Stones",
        "list | towns | here <name> | remove <name>\n'towns' adds a stone in every town that has none; 'here' puts the stone of that town where you stand, and moves it if it already has one")]
    public static void Command(Session session, params string[] args)
    {
        var verb = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        var town = string.Join(" ", args.Skip(1)).Trim();

        void Say(string text) => session.Network.EnqueueSend(new GameMessageSystemChat(text, ChatMessageType.Broadcast));

        if (verb == "list")
        {
            foreach (var s in Settings.Stones)
                Say($"{s.Town}: {s.Cell} {s.X:0.0} {s.Y:0.0}");
            if (Settings.Stones.Count == 0)
                Say("There are no Vault Stones.");
            return;
        }

        if (verb == "towns")
        {
            var missing = Settings.Towns().Where(t => !Settings.Stones.Any(s => s.Town.Equals(t.Town, StringComparison.OrdinalIgnoreCase))).ToList();
            Settings.Stones.AddRange(missing);
            Settings.Save();

            // Those in parts of the world that are loaded now appear at once, the others when somebody comes there.
            foreach (var block in LandblockManager.GetLoadedLandblocks())
                foreach (var place in missing.Where(p => p.CellId >> 16 == block.Id.Landblock))
                    block.EnqueueAction(new ActionEventDelegate(() => Place(block, place)));
            Say(missing.Count == 0 ? "Every town has its Vault Stone already." : $"Vault Stones added in {missing.Count} towns: {string.Join(", ", missing.Select(m => m.Town))}.");
            return;
        }

        if (town == "" || (verb != "here" && verb != "remove"))
        {
            Say("Usage: /vaultstone list | towns | here <name> | remove <name>");
            return;
        }

        var old = Settings.Stones.FirstOrDefault(s => s.Town.Equals(town, StringComparison.OrdinalIgnoreCase));
        if (verb == "remove" && old == null)
        {
            Say($"There is no Vault Stone called {town}.");
            return;
        }

        if (old != null)                                   // "remove", or "here" for a town that has one: the old one goes
        {
            Settings.Stones.Remove(old);
            lock (Placed)
                foreach (var stone in Placed.Where(s => !s.IsDestroyed && old.IsAt(s.Location)))
                    Remove(stone);
        }

        if (verb == "here")
        {
            var at = session.Player.Location;
            var place = new StonePlace
            {
                Town = old?.Town ?? town,
                Cell = $"0x{at.Cell:X8}",
                X = at.PositionX,
                Y = at.PositionY,
                Z = at.PositionZ,
                RotationW = at.RotationW,
                RotationZ = at.RotationZ
            };
            Settings.Stones.Add(place);

            var block = session.Player.CurrentLandblock;
            block.EnqueueAction(new ActionEventDelegate(() => Place(block, place)));
            Say($"Vault Stone of {place.Town} placed here. Step back a little to see it.");
        }
        else
            Say($"Vault Stone of {old.Town} removed. The vaults and what is in them are not touched.");

        Settings.Save();
    }
}

/// <summary>
/// ACE only keeps those parts of the world in memory where somebody is. <c>SpawnDynamicShardObjects</c> is one of the last steps when
/// a landblock is loaded, so this is the moment to put our stones there, every time.
/// </summary>
[HarmonyPatch(typeof(Landblock), "SpawnDynamicShardObjects")]
internal static class LandblockLoaded
{
    private static void Postfix(Landblock __instance) => Mod.PlaceStones(__instance);
}

/// <summary>
/// ACE saves things that lie around to the database and brings them back later. The stones come from the settings file each time;
/// if ACE saved them too, there would be one more after every restart.
/// </summary>
[HarmonyPatch(typeof(WorldObject), nameof(WorldObject.IsDynamicThatShouldPersistToShard))]
internal static class StonesAreNotSaved
{
    private static void Postfix(WorldObject __instance, ref bool __result)
    {
        if (__instance is Stone)
            __result = false;
    }
}

/// <summary>
/// <c>Player.TrackObject</c> is where the server tells a player's game "there is a thing here". Several vaults can stand in the same
/// spot, one for each account that has somebody near. Returning false skips the message, and that player never learns of it.
/// </summary>
[HarmonyPatch(typeof(Player), nameof(Player.TrackObject))]
internal static class OnlyYourOwn
{
    private static bool Prefix(Player __instance, WorldObject worldObject)
        => worldObject is not VaultBox box || box.BelongsTo(__instance);
}

/// <summary>
/// Players should bump into a stone. In the server all vaults are ethereal (see <see cref="Weenies.Box"/>), so this changes the message
/// "there is a thing here" for vaults: solid. The only thing in this spot that the player's game knows of besides the vault is the
/// place, which is ethereal.
/// </summary>
/// <remarks>
/// Up to v1.1.0 it was the other way around: solid place, ethereal vault. But the game looks for a free spot for every new thing, also
/// for ethereal ones. If it heard of the place first, the vault was shown 2.4 m beside it. The server then found the player close
/// enough and opened the vault, and one second later the game found him too far away and closed it again.
/// </remarks>
[HarmonyPatch(typeof(WorldObject), "SerializePhysicsData")]
internal static class SolidForItsOwner
{
    private static void Prefix(BinaryWriter writer, out long __state) => __state = writer.BaseStream.Position;

    // The message begins with 4 bytes that say what follows; the next 4 are the state.
    private static void Postfix(WorldObject __instance, BinaryWriter writer, long __state)
    {
        if (__instance is not VaultBox)
            return;
        var end = writer.BaseStream.Position;
        writer.BaseStream.Position = __state + 4;
        writer.Write((uint)PhysicsState.IgnoreCollisions);         // means "doesn't care who bumps into it"; without Ethereal it is solid
        writer.BaseStream.Position = end;
    }
}
