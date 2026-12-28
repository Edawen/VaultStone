// VaultStone - a mod for the ACEmulator server (Asheron's Call)
// Copyright (c) 2026 Edward Teach Computing
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Settings.cs - what the owner of the server can change: Settings.json next to VaultStone.dll. It is written at the first start.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using ACE.Entity;

namespace VaultStone;

/// <summary>Where one stone stands. The numbers are those that the command <c>/loc</c> shows in the game.</summary>
public class StonePlace
{
    /// <summary>A name for the commands and the log. It doesn't have to be a real town.</summary>
    public string Town { get; set; } = "";

    /// <summary>The cell as a hex number, as /loc shows it, for example "0xA9B40032". The first four digits are the landblock.</summary>
    public string Cell { get; set; } = "";

    /// <summary>Meters from the west edge of the landblock (0 to 192).</summary>
    public float X { get; set; }

    /// <summary>Meters from the south edge of the landblock (0 to 192).</summary>
    public float Y { get; set; }

    /// <summary>Height. 0 = on the ground.</summary>
    public float Z { get; set; }

    /// <summary>Which way it faces: two parts of a quaternion. W = 1, Z = 0 is north. The other two parts are 0 for things that stand upright.</summary>
    public float RotationW { get; set; } = 1;

    /// <inheritdoc cref="RotationW"/>
    public float RotationZ { get; set; }

    /// <summary><see cref="Cell"/> as a number.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public uint CellId => Convert.ToUInt32(Cell.Replace("0x", ""), 16);

    /// <summary>Is that position this place? Half a meter off is close enough; the cell may differ, because ACE works it out again from X and Y.</summary>
    public bool IsAt(Position p) => p.Cell >> 16 == CellId >> 16 && Math.Abs(p.PositionX - X) < 0.5f && Math.Abs(p.PositionY - Y) < 0.5f;
}

/// <summary>The contents of Settings.json.</summary>
public class Settings
{
    /// <summary>How many things fit into a vault, not counting packs: 1 to 255.</summary>
    public int ItemSlots { get; set; } = 100;

    /// <summary>How many packs fit into a vault: 0 to 24. The game's window has room for 7.</summary>
    public int PackSlots { get; set; } = 7;

    /// <summary>
    /// Color of the crystal: the number of a palette (a table of 2048 colors) in the game's own files. 0x0400196A is a red one.
    /// 0 leaves it blue, like the Bind Stone. JSON has no hex numbers, so the file shows 67115370.
    /// </summary>
    public uint StonePalette { get; set; } = 0x0400196A;

    /// <summary>All stones. Every one opens the same vault.</summary>
    public List<StonePlace> Stones { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(Path.GetDirectoryName(typeof(Settings).Assembly.Location) ?? ".", "Settings.json");

    /// <summary>Reads Settings.json, or makes one with a stone in Holtburg if there is none.</summary>
    public static Settings Load()
    {
        if (File.Exists(FilePath))
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();

        var fresh = new Settings
        {
            Stones = { new StonePlace { Town = "Holtburg", Cell = "0xA9B40032", X = 141.5f, Y = 44.5f } }     // next to the Bind Stone
        };
        fresh.Save();
        return fresh;
    }

    /// <summary>Writes Settings.json.</summary>
    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
}
