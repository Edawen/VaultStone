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

    /// <summary>
    /// A place in each of the 25 towns that have a Bind Stone, a few steps from it on free and level ground. All were looked at in the
    /// game. A new Settings.json starts with these, and <c>/vaultstone towns</c> adds those that are missing.
    /// </summary>
    public static List<StonePlace> Towns() => new()
    {
        new() { Town = "Al-Arqas", Cell = "0x9058002C", X = 142.7f, Y = 93.7f },
        new() { Town = "Al-Jalima", Cell = "0x85890029", X = 121.5f, Y = 20.8f },
        new() { Town = "Arwic", Cell = "0xC5A9000C", X = 38.6f, Y = 93.3f },
        new() { Town = "Baishi", Cell = "0xCD410016", X = 59.5f, Y = 121.4f },
        new() { Town = "Cragstone", Cell = "0xBC9F0038", X = 160.5f, Y = 174.4f },
        new() { Town = "Eastham", Cell = "0xCE950035", X = 158.1f, Y = 99.7f },
        new() { Town = "Glenden Wood", Cell = "0xA1A40030", X = 141.7f, Y = 168.1f },
        new() { Town = "Hebian-to", Cell = "0xE74E0023", X = 119.4f, Y = 59f },
        new() { Town = "Holtburg", Cell = "0xA9B4002A", X = 141.5f, Y = 44.5f },
        new() { Town = "Khayyaban", Cell = "0x9D43003A", X = 189.6f, Y = 40f },
        new() { Town = "Lin", Cell = "0xDA3A0040", X = 177.8f, Y = 186.2f },
        new() { Town = "Lytelthorpe", Cell = "0xBF80003C", X = 188.9f, Y = 86f },
        new() { Town = "Mayoi", Cell = "0xE532002F", X = 123.2f, Y = 151.5f },
        new() { Town = "Nanto", Cell = "0xE63D0027", X = 106.5f, Y = 148.2f },
        new() { Town = "Qalabar", Cell = "0x9722000F", X = 36.9f, Y = 149.5f },
        new() { Town = "Rithwic", Cell = "0xC88D0009", X = 46.3f, Y = 15.2f },
        new() { Town = "Samsur", Cell = "0x987B0008", X = 17f, Y = 172.3f },
        new() { Town = "Sawato", Cell = "0xC95B0027", X = 116.2f, Y = 159f },
        new() { Town = "Shoushi", Cell = "0xDA550020", X = 93.6f, Y = 177.8f },
        new() { Town = "Tou-Tou", Cell = "0xF559003D", X = 181.6f, Y = 102.8f },
        new() { Town = "Tufa", Cell = "0x856D0030", X = 133.4f, Y = 189.4f },
        new() { Town = "Uziz", Cell = "0xA25F0038", X = 154.6f, Y = 182.3f },
        new() { Town = "Yanshi", Cell = "0xB470002D", X = 132.7f, Y = 112.1f },
        new() { Town = "Yaraq", Cell = "0x7D640012", X = 54.2f, Y = 38.1f },
        new() { Town = "Zaikhal", Cell = "0x8090001A", X = 75.5f, Y = 37.1f },
    };

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(Path.GetDirectoryName(typeof(Settings).Assembly.Location) ?? ".", "Settings.json");

    /// <summary>Reads Settings.json, or makes one with a stone in every town if there is none.</summary>
    public static Settings Load()
    {
        if (File.Exists(FilePath))
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();

        var fresh = new Settings { Stones = Towns() };
        fresh.Save();
        return fresh;
    }

    /// <summary>Writes Settings.json.</summary>
    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
}
