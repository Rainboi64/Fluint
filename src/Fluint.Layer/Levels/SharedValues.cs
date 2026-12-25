//
// SharedValues.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Levels;

// Values that belong to a level and not to one script in it. Scripts meet in them by name: one makes it rain, another one lets
// things grow where it is wet, and neither knows of the other. Each of these is on an entity of its own that is no object,
// like the colour of a material, so undo, saving and several users work as for everything else.

/// <summary>A grid of the level, that values can have one of in every cell.</summary>
/// <param name="Name">Scripts and values find it by this.</param>
/// <param name="East">The number of cells along x.</param>
/// <param name="Up">The number of cells along y. 1 for a flat one.</param>
/// <param name="South">The number of cells along z.</param>
/// <param name="At">The corner with the smallest coordinates, in metres.</param>
/// <param name="Cell">The length of a side of a cell, in metres.</param>
/// <param name="Wraps">Whether what leaves on one side comes back on the other.</param>
[Component("fluint.grid")]
public readonly record struct SharedGrid(string Name, int East, int Up, int South, Vector3 At, float Cell, bool Wraps = false)
{
    /// <summary>The same as flows and scripts have it, without layers.</summary>
    [JsonIgnore]
    public CellGridInfo Info => new(East, Up, South, At, Cell, Wraps, []);

    public static SharedGrid From(string name, CellGridInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new SharedGrid(name, info.East, info.Up, info.South, info.At, info.CellSize, info.Wraps);
    }

    // Vector3.Equals accepts a small difference; undo needs "exactly the value I left".
    public bool Equals(SharedGrid other)
    {
        return (Name, East, Up, South, Cell, Wraps) == (other.Name, other.East, other.Up, other.South, other.Cell, other.Wraps) && Exact.Same(At, other.At);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Name, East, Up, South, Cell, Wraps);
    }
}

/// <summary>A value of the level: one for all of it, or one in every cell of a grid.</summary>
/// <param name="Name">Scripts find it by this. It is unique in the level.</param>
/// <param name="Type">One of the types of scripts, see <see cref="Scripts.ScriptTypes" />.</param>
/// <param name="Grid">The grid whose cells have it, or empty for one that the whole level has.</param>
/// <param name="Default">What it starts with, as JSON, or null for nothing.</param>
/// <param name="Min">For a number: the lowest it can be.</param>
/// <param name="Max">And the highest.</param>
/// <param name="About">What it is.</param>
[Component("fluint.value")]
public readonly record struct SharedValue(string Name, string Type, string Grid = "", string? Default = null, double? Min = null, double? Max = null, string About = "");

/// <summary>Some of the cells of a value, those of one tile. Only tiles in which something is not the default are in a level.</summary>
/// <param name="Value">The name of the value.</param>
/// <param name="Tile">See <see cref="LevelField.TileOf" />.</param>
/// <param name="IsByHand">
///     Whether this is what somebody has changed by hand. It is added to what the scripts have made, so both stay when either
///     changes. Otherwise it is what was kept of a run.
/// </param>
/// <param name="Cells">The cells of the tile, see <see cref="Pack" />.</param>
[Component("fluint.cells")]
public readonly record struct SharedCells(string Value, int Tile, bool IsByHand, string Cells)
{
    /// <summary>Numbers as text that is short when many are the same.</summary>
    public static string Pack(ReadOnlySpan<float> numbers)
    {
        var bytes = new byte[numbers.Length * 4];
        for (var i = 0; i < numbers.Length; i++)
        {
            // The first bytes of all of them, then the second ones: beside each other they are alike.
            var bits = BitConverter.SingleToUInt32Bits(numbers[i]);
            for (var part = 0; part < 4; part++)
            {
                bytes[part * numbers.Length + i] = (byte)(bits >> (8 * part));
            }
        }

        using var packed = new MemoryStream();
        using (var stream = new DeflateStream(packed, CompressionLevel.Optimal, true))
        {
            stream.Write(bytes);
        }

        return Convert.ToBase64String(packed.GetBuffer(), 0, (int)packed.Length);
    }

    /// <summary>The opposite of <see cref="Pack" />.</summary>
    /// <returns>False when the text is damaged or has another number of cells. Then they are all 0.</returns>
    public bool TryUnpack(Span<float> numbers)
    {
        numbers.Clear();
        try
        {
            var bytes = new byte[numbers.Length * 4];
            using var stream = new DeflateStream(new MemoryStream(Convert.FromBase64String(Cells ?? "")), CompressionMode.Decompress);
            stream.ReadExactly(bytes);
            Span<byte> one = stackalloc byte[4];
            for (var i = 0; i < numbers.Length; i++)
            {
                for (var part = 0; part < 4; part++)
                {
                    one[part] = bytes[part * numbers.Length + i];
                }

                numbers[i] = BinaryPrimitives.ReadSingleLittleEndian(one);
            }

            return true;
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException or EndOfStreamException)
        {
            return false;
        }
    }
}

/// <summary>
///     The object is a smooth surface over a flat grid. In every cell it is as high as a value of the level says, in metres above the
///     grid. Things stand on it and collide with it.
/// </summary>
/// <remarks>Its material can be a script that reads other values of the level, for what is wet or burnt.</remarks>
/// <param name="Value">The name of the value, which every cell of a flat grid has.</param>
/// <param name="Material">What it is made of.</param>
[Component("fluint.surface")]
public readonly record struct HeightSurface(string Value, string Material);
