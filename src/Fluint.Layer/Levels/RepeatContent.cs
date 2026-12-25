//
// RepeatContent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>What a <see cref="Repeat" /> shows beside the first: one shape and the places where it is.</summary>
/// <remarks>It never changes. When the first does, or the numbers, there is a new one, so the same object means that it looks the same.</remarks>
public sealed class RepeatContent
{
    /// <summary>All repeats of a level together show at most this many objects.</summary>
    public const long MostPieces = 1_000_000;

    // By what it was made from. Forgotten together with that.
    private static readonly ConditionalWeakTable<Solid, Solid> Mirrored = [];

    private readonly Pose _frame;
    private LevelBounds? _bounds;
    private bool _hasBounds;
    private PrefabContent? _content;

    internal RepeatContent(Pose frame, ImmutableArray<LevelPiece> shape, ImmutableArray<Pose> places, string? problem)
    {
        (_frame, Shape, Places, Problem) = (frame, shape, places, problem);
    }

    /// <summary>What is in one of them. A mirror has its mirrored form here. <see cref="LevelPiece.Pose" /> is relative to a place, and for the first that would be the world.</summary>
    public ImmutableArray<LevelPiece> Shape
    {
        get;
    }

    /// <summary>Where the others are, without the first, as movements in the world.</summary>
    public ImmutableArray<Pose> Places
    {
        get;
    }

    /// <summary>Why the others are not shown, as a sentence, or null.</summary>
    public string? Problem
    {
        get;
    }

    /// <summary>The box around all but the first, or null when there is nothing.</summary>
    public LevelBounds? Bounds
    {
        get
        {
            if (!_hasBounds)
            {
                foreach (var place in Places)
                {
                    foreach (var piece in Shape)
                    {
                        _bounds = LevelBounds.Union(_bounds, (piece with { Pose = place.ToWorld(piece.Pose) }).Bounds());
                    }
                }

                _hasBounds = true;
            }

            return _bounds;
        }
    }

    /// <summary>The same as a list of all pieces, for those who look at each. They are relative to the repeat and are called <c>2/post</c>, <c>3/post</c> and so on.</summary>
    public PrefabContent Content => _content ??= new PrefabContent(Flatten, (long)Shape.Length * Places.Length, Problem == null ? [] : [Problem]);

    /// <summary>Whether a piece of <see cref="Content" /> belongs to one of the others, and to which: 0 for the second.</summary>
    public int PlaceOfPiece(int piece)
    {
        return Shape.IsEmpty ? 0 : piece / Shape.Length;
    }

    private ImmutableArray<LevelPiece> Flatten()
    {
        var pieces = ImmutableArray.CreateBuilder<LevelPiece>(Shape.Length * Places.Length);
        for (var i = 0; i < Places.Length; i++)
        {
            var number = (i + 2).ToString(CultureInfo.InvariantCulture);
            foreach (var piece in Shape)
            {
                pieces.Add(piece with { Name = $"{number}/{piece.Name}", Pose = _frame.ToLocal(Places[i].ToWorld(piece.Pose)) });
            }
        }

        return pieces.MoveToImmutable();
    }

    /// <summary>A piece in the world as it is behind a mirror, see <see cref="Repeat.Reflect" />.</summary>
    /// <remarks>
    ///     The shape is mirrored along its own X axis, and the rest is a turn. So a box stays a box along its own axes however the mirror stands,
    ///     and however often the mirror is moved, the shape is made once.
    /// </remarks>
    public static LevelPiece Mirror(LevelPiece piece, Pose mirror)
    {
        var place = Mirror(piece.Pose, mirror);
        var result = piece with
        {
            Pose = place,
            // Fixed to the world it lies as it would there. Fixed to a prefab it is as in one that was mirrored along its X axis.
            TexturePose = piece.TexturePose == piece.Pose ? place
                : new Pose(new Vector3(0 - piece.TexturePose.Position.X, piece.TexturePose.Position.Y, piece.TexturePose.Position.Z),
                    new Quaternion(piece.TexturePose.Rotation.X, 0 - piece.TexturePose.Rotation.Y, 0 - piece.TexturePose.Rotation.Z, piece.TexturePose.Rotation.W))
        };
        // A box that stands on its origin looks the same.
        return piece.Box != null || piece.Solid is not { } solid ? result : result with { Solid = MirroredAlongX(solid) };
    }

    /// <summary>Where something is behind the mirror when its own shape is mirrored along its X axis.</summary>
    internal static Pose Mirror(Pose pose, Pose mirror)
    {
        // Two mirrors are a turn: a mirror is half a turn about its normal with every sign changed, and two changes cancel.
        var normal = mirror.DirectionToWorld(new Double3(0, 1, 0)).Normalized();
        var turn = new Quaternion((float)normal.X, (float)normal.Y, (float)normal.Z, 0) * pose.Rotation * new Quaternion(1, 0, 0, 0);
        turn = turn.W < 0 ? new Quaternion(-turn.X, -turn.Y, -turn.Z, -turn.W) : turn;
        return new Pose(Repeat.Reflect(mirror, pose.Position).ToVector3(), Quaternion.Normalize(turn));
    }

    private static Solid MirroredAlongX(Solid solid)
    {
        return Mirrored.GetValue(solid, static original =>
        {
            var shape = original.WithPositions(vertex => new Vector3(0 - vertex.Position.X, vertex.Position.Y, vertex.Position.Z)).Reversed(original.Orientation);
            return shape.WithFaces(face =>
            {
                var (normal, now) = (original.Normal(original.Face(face.Id)), shape.Normal(face));
                return face.Mapping.Space == TextureSpace.World || normal == Double3.Zero || now == Double3.Zero ? face
                    : face with { Mapping = face.Mapping.LyingAs(face.Mapping, original.Position(face.Vertices[0]), normal, Pose.Identity, Flip, now, Pose.Identity) };
            });
        });

        static Double3 Flip(Double3 point)
        {
            return new Double3(0 - point.X, point.Y, point.Z);
        }
    }
}
