//
// WorldObject.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;

namespace Fluint.Layer.Playing;

/// <summary>A block to be made.</summary>
/// <param name="Pose">The middle of it, and how it is turned.</param>
/// <param name="Size">In metres. Zero makes an entity, which is a point; it needs a class.</param>
/// <param name="Material">The material, or empty.</param>
/// <param name="Class">A class such as <c>light</c>, or empty for a plain block.</param>
/// <param name="NeedsRoom">Only when nothing was there before the tick, and only one of several that want the same place.</param>
/// <remarks>Compares exactly, because what is shown stays the same object as long as it looks the same.</remarks>
public readonly record struct WorldShape(UprightPose Pose, Vector3 Size, string Material, string Class = "", bool NeedsRoom = false)
{
    /// <summary>How it is turned when that is more than a direction, which <see cref="Pose" /> has too. Null for a block that stands upright.</summary>
    public Quaternion? Turn
    {
        get;
        init;
    }

    /// <summary>Whether it is loose from the beginning. Null for what the marks in its prefab say, and nothing without them.</summary>
    public WorldLoose? Loose
    {
        get;
        init;
    }

    /// <summary>What it is pushed with at the beginning, or null.</summary>
    public WorldPush? Push
    {
        get;
        init;
    }

    /// <summary>A prefab to put a copy of there instead of a block, or empty. Its origin comes to the place, and the size does not count. The player has to know it, see <see cref="IPlaySource.Prefabs" />.</summary>
    public string Prefab
    {
        get => field ?? "";
        init;
    }

    public PropertyMap Properties
    {
        get => field ?? PropertyMap.Empty;
        init;
    }

    public bool Equals(WorldShape other)
    {
        return Prefab == other.Prefab && Loose == other.Loose && Push == other.Push && Properties.Equals(other.Properties) && (Turn is { } turn ? other.Turn is { } otherTurn && Exact.Same(turn, otherTurn) : other.Turn == null) && Pose.Equals(other.Pose) && Exact.Same(Size, other.Size) && Material == other.Material && Class == other.Class && NeedsRoom == other.NeedsRoom;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Pose, Exact.Hash(Size), Material, Class, Prefab);
    }
}

/// <param name="IsLoose">It falls and collides from now on. Otherwise it stays where it is.</param>
/// <param name="Apart">Each piece of a group or a copy falls for itself. Otherwise all of it is one piece.</param>
public readonly record struct WorldLoose(bool IsLoose, bool Apart = false);

/// <param name="Speed">How much faster it gets, in metres per second.</param>
/// <param name="Turning">How much faster it turns, as an axis in radians per second.</param>
public sealed record WorldPush(Vector3 Speed, Vector3 Turning)
{
    /// <summary>Both together. Null is none.</summary>
    public static WorldPush? operator +(WorldPush? one, WorldPush? other)
    {
        return one == null ? other : other == null ? one : new WorldPush(one.Speed + other.Speed, one.Turning + other.Turning);
    }
}

/// <summary>An object while a script runs. It never changes; a changed object is a new one with the same number.</summary>
public sealed record WorldObject : IItem
{
    /// <summary>Which one it is. Objects that were in the level at the start come first, oldest first.</summary>
    public required int Number
    {
        get;
        init;
    }

    public required string Name
    {
        get;
        init;
    }

    public string Class
    {
        get;
        init;
    } = "";

    /// <summary>The material of its first face, or empty for an entity without a shape.</summary>
    public string Material
    {
        get;
        init;
    } = "";

    public PropertyMap Properties
    {
        get;
        init;
    } = PropertyMap.Empty;

    /// <summary>For a copy that was made while something plays: of which prefab. Otherwise empty.</summary>
    public string Prefab
    {
        get;
        init;
    } = "";

    /// <summary>For something in a copy of a prefab whose parts are known one by one: the number of the copy. It can only be seen from inside of that. Otherwise null.</summary>
    public int? In
    {
        get;
        init;
    }

    /// <summary>When it is loose: the number of the object that is the piece it falls with, which can be itself, a group or a copy. Otherwise null.</summary>
    public int? FallsWith
    {
        get;
        init;
    }

    /// <summary>For something loose: how fast its place moves, in metres per second.</summary>
    public Vector3 Speed
    {
        get;
        init;
    }

    /// <summary>For something loose: the axis it turns about, as long as it is fast, in radians per second.</summary>
    public Vector3 Turning
    {
        get;
        init;
    }

    /// <summary>For something loose: it lies still until something touches it.</summary>
    public bool IsAsleep
    {
        get;
        init;
    }

    /// <summary>Whether it is there but not to be seen or met.</summary>
    public bool IsHidden
    {
        get;
        init;
    }

    /// <summary>Whether it is no thing in space, such as a joint or the air. It is only known to who points at it, and nobody meets it or counts it.</summary>
    public bool IsOnlyPointedAt
    {
        get;
        init;
    }

    /// <summary>Where its other components are at rest, or null for what was made while something plays.</summary>
    public ItemSource? Source
    {
        get;
        init;
    }

    /// <summary>The components that are not what they are at rest.</summary>
    public ItemParts Parts
    {
        get;
        init;
    } = ItemParts.None;

    /// <summary>How large it is now along its own axes, when that is not as in the level.</summary>
    public Vector3? OwnSize
    {
        get;
        init;
    }

    /// <inheritdoc />
    public Vector3 Size => OwnSize ?? Source?.Size ?? Shape.Size;

    /// <summary>The same with another size. The middle of it stays.</summary>
    public WorldObject WithSize(Vector3 size)
    {
        return this with { OwnSize = size, Shape = new LevelBounds(size * -0.5f, size * 0.5f), ShapeTurn = Quaternion.Identity };
    }

    /// <inheritdoc />
    public bool TryGet<T>(out T part) where T : struct
    {
        part = default;
        if (typeof(T) == typeof(Loose))
        {
            // A script can have made it loose, or have taken hold of it.
            Source?.Document.Registry.TryGet(Source.Entity, out part);
            return FallsWith != null;
        }

        if (!ReferenceEquals(Parts, ItemParts.None) && Parts.Knows(out part, out var isThere))
        {
            return isThere;
        }

        if (Source is { } source)
        {
            return source.Document.Registry.TryGet(source.Entity, out part);
        }

        return false;
    }

    /// <summary>The group it is in, or empty.</summary>
    public string Group
    {
        get;
        init;
    } = "";

    public required UprightPose Pose
    {
        get;
        init;
    }

    /// <summary>The box around it when it is at zero and looks in <see cref="ShapeDirection" />.</summary>
    public required LevelBounds Shape
    {
        get;
        init;
    }

    public float ShapeDirection
    {
        get;
        init;
    }

    /// <summary>How it is turned, with every tilt.</summary>
    public Quaternion Turn
    {
        get;
        init;
    } = Quaternion.Identity;

    /// <summary>How it was turned when <see cref="Shape" /> was measured. Null when it has only been turned about the axis up since, so that <see cref="ShapeDirection" /> says enough.</summary>
    public Quaternion? ShapeTurn
    {
        get;
        init;
    }

    /// <summary>Where it is, with every tilt.</summary>
    public Pose Place => new(Pose.Position, Turn);

    /// <summary>The box of the script that made it, or null when it was in the level at the start.</summary>
    public string? MadeBy
    {
        get;
        init;
    }

    /// <summary>
    ///     The box around it in the level. For an object that was turned by something else than a quarter turn it can be larger
    ///     than needed.
    /// </summary>
    public LevelBounds Bounds
    {
        get
        {
            if (ShapeTurn is { } before)
            {
                return Tilted(Turn * Quaternion.Conjugate(before));
            }

            var turn = Math.Abs((double)Pose.Direction - ShapeDirection) % 180;
            if (turn == 0)
            {
                var half = Math.Abs((double)Pose.Direction - ShapeDirection) % 360 == 0 ? 1 : -1;
                var (a, b) = (Shape.Min * new Vector3(half, 1, half), Shape.Max * new Vector3(half, 1, half));
                return new LevelBounds(Vector3.Min(a, b) + Pose.Position, Vector3.Max(a, b) + Pose.Position);
            }

            var radians = (Pose.Direction - ShapeDirection) * Math.PI / 180;
            var (sin, cos) = turn == 90 ? (Math.Sign(Math.Sin(radians)), 0) : Math.SinCos(radians);
            var center = Shape.Center;
            var size = Shape.Size * 0.5f;
            var x = center.X * cos + center.Z * sin;
            var z = center.Z * cos - center.X * sin;
            var wide = Math.Abs(cos) * size.X + Math.Abs(sin) * size.Z;
            var deep = Math.Abs(sin) * size.X + Math.Abs(cos) * size.Z;
            return new LevelBounds(new Vector3((float)(x - wide), Shape.Min.Y, (float)(z - deep)) + Pose.Position,
                new Vector3((float)(x + wide), Shape.Max.Y, (float)(z + deep)) + Pose.Position);
        }
    }

    private LevelBounds Tilted(Quaternion turn)
    {
        var least = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var most = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (var corner = 0; corner < 8; corner++)
        {
            Double3 at = new Vector3((corner & 1) == 0 ? Shape.Min.X : Shape.Max.X, (corner & 2) == 0 ? Shape.Min.Y : Shape.Max.Y, (corner & 4) == 0 ? Shape.Min.Z : Shape.Max.Z);
            var turned = Levels.Pose.Rotate(turn, at).ToVector3();
            (least, most) = (Vector3.Min(least, turned), Vector3.Max(most, turned));
        }

        return new LevelBounds(least + Pose.Position, most + Pose.Position);
    }

    /// <summary>A property as a number: <c>true</c> is 1, and what is missing or is no number is the default.</summary>
    public double NumberOf(string property, double otherwise = 0)
    {
        return Properties[property] switch
        {
            null => otherwise,
            "true" => 1,
            "false" => 0,
            var text => double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : otherwise
        };
    }
}
