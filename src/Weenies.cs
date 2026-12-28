// VaultStone - a mod for the ACEmulator server (Asheron's Call)
// Copyright (c) 2026 Edward Teach Computing
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Weenies.cs - the descriptions of our two things.
//
// A "weenie" is Turbine's word for the template of a thing: its name, looks, size, what it can do. Every thing in the world is made
// from one. ACE has more than 40,000 of them in its world database. A weenie is only a set of numbered properties, so a new one can be
// made in memory by copying one that exists and changing a few of them. That way the world database stays untouched, and the
// player's game needs no new files, because the looks are ones that it already has.

using System;
using System.Collections.Generic;

using ACE.Database;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Entity.Models;

namespace VaultStone;

/// <summary>Makes the templates of <see cref="VaultStone.Stone"/> and <see cref="VaultBox"/>.</summary>
internal static class Weenies
{
    /// <summary>Our own numbers, far above those in the world database. BoxClass is also how the vaults are found in the shard database: don't change it.</summary>
    public const uint StoneClass = 8_800_001, BoxClass = 8_800_002;

    /// <summary>Things in ACE's world database that we copy from.</summary>
    private const uint BindStone = 27547, HouseStorage = 9687;

    /// <summary>A copy of a weenie with a new number. The tables are copied too, because ACE keeps the original in memory for everybody.</summary>
    private static Weenie Copy(uint from, uint id, string name)
    {
        var w = DatabaseManager.World.GetCachedWeenie(from) ?? throw new KeyNotFoundException($"the world database has no item {from}");
        var copy = new Weenie
        {
            WeenieClassId = id,
            ClassName = name,
            WeenieType = w.WeenieType,
            PropertiesBool = new Dictionary<PropertyBool, bool>(w.PropertiesBool),
            PropertiesDID = new Dictionary<PropertyDataId, uint>(w.PropertiesDID),           // DID = number of a file in the game's data
            PropertiesFloat = new Dictionary<PropertyFloat, double>(w.PropertiesFloat),
            PropertiesInt = new Dictionary<PropertyInt, int>(w.PropertiesInt),
            PropertiesString = new Dictionary<PropertyString, string>(w.PropertiesString),
        };

        // CRITICAL. -1 = never. Without it ACE clears a thing away after 5 minutes, like something a player dropped
        // (WorldObject.IsDecayable / Decay), and deletes it from the database. For the vault that means everything in it.
        copy.PropertiesFloat[PropertyFloat.TimeToRot] = -1;
        return copy;
    }

    /// <summary>
    /// Ethereal = things pass through it. Each flag is written down twice: as a bit of PhysicsState and as a property of its own. If
    /// both are there, ACE goes by the property, and the Bind Stone has one that says "not ethereal".
    /// </summary>
    private static void MakeEthereal(Weenie w, PhysicsState more = 0)
    {
        w.PropertiesInt[PropertyInt.PhysicsState] = (int)(PhysicsState.Ethereal | PhysicsState.IgnoreCollisions | more);
        w.PropertiesBool[PropertyBool.Ethereal] = true;
        w.PropertiesBool[PropertyBool.IgnoreCollisions] = true;
    }

    /// <summary>
    /// The place in town. It isn't drawn, can't be selected and nothing bumps into it. What players see, use and bump into is their
    /// vault, which stands in the same spot.
    /// </summary>
    public static Weenie Stone()
    {
        var w = Copy(BindStone, StoneClass, "vaultstoneplace");
        w.PropertiesString[PropertyString.Name] = "Vault Stone (place)";
        w.PropertiesString.Remove(PropertyString.Use);
        w.PropertiesString.Remove(PropertyString.UseMessage);
        MakeEthereal(w, PhysicsState.NoDraw);
        w.PropertiesInt[PropertyInt.ShowableOnRadar] = (int)RadarBehavior.ShowNever;
        w.PropertiesBool[PropertyBool.UiHidden] = true;
        return w;
    }

    /// <summary>The vault: works like the storage chest of a house, looks like the Bind Stone.</summary>
    public static Weenie Box(Settings s)
    {
        var w = Copy(HouseStorage, BoxClass, "vaultbox");

        // The looks: model, colors, sounds, icon.
        var looks = Copy(BindStone, BoxClass, "");
        w.PropertiesDID = looks.PropertiesDID;
        w.PropertiesInt[PropertyInt.PaletteTemplate] = looks.PropertiesInt[PropertyInt.PaletteTemplate];

        w.PropertiesString[PropertyString.Name] = "Vault Stone";
        w.PropertiesString[PropertyString.Use] = "Use this stone to open your vault. All characters on your account share it, and every Vault Stone opens the same one.";
        w.PropertiesInt.Remove(PropertyInt.EncumbranceVal);        // a stone in the ground has no weight and no price
        w.PropertiesInt.Remove(PropertyInt.Value);

        // The game sends these two as single bytes.
        w.PropertiesInt[PropertyInt.ItemsCapacity] = Math.Clamp(s.ItemSlots, 1, 255);
        w.PropertiesInt[PropertyInt.ContainersCapacity] = Math.Clamp(s.PackSlots, 0, 24);

        // Vaults of several accounts stand in the same spot, and solid ones would push each other
        // away. A player's game only knows the vault of its own account, and is told that it is solid: see SolidForItsOwner in Mod.cs.
        MakeEthereal(w);

        w.PropertiesInt[PropertyInt.ShowableOnRadar] = (int)RadarBehavior.ShowAlways;
        w.PropertiesInt[PropertyInt.RadarBlipColor] = (int)RadarColor.Red;
        w.PropertiesBool[PropertyBool.Stuck] = true;               // can't be picked up
        w.PropertiesFloat[PropertyFloat.UseRadius] = 3;            // meters; from farther away the player walks up to it first
        return w;
    }
}
