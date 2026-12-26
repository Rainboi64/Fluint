//
// PrefabContent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>A solid or a point: what is left of a level when groups are opened and copies of prefabs resolved.</summary>
/// <param name="Id">The id of the object. In a copy it is the one inside the prefab, so all copies have the same.</param>
/// <param name="Name">The object's name, in a copy with the name of the copy in front: <c>door-1/frame</c>.</param>
/// <param name="Solid">The shape, or null for a point. All copies of a prefab in the same size share one object.</param>
/// <param name="Pose">Where it is.</param>
/// <param name="TexturePose">
///     Where it is as far as textures are concerned. For what is in a prefab that is its place in the prefab: a texture that is
///     fixed to the world is fixed to the prefab there, so that all copies look the same.
/// </param>
public sealed record LevelPiece(StableId Id, string Name, Solid? Solid, Pose Pose, Pose TexturePose)
{
    private readonly PieceBox? _box;
    private readonly Solid? _solid = Solid;

    /// <summary>The shape, or null for a point. That of a <see cref="Box" /> is made when somebody asks for it.</summary>
    public Solid? Solid
    {
        get => _solid ?? _box?.Solid;
        init => (_solid, _box) = (value, null);
    }

    /// <summary>The shape when it is known to be nothing but a box, which needs much less memory. Ask this first when there can be very many.</summary>
    public PieceBox? Box
    {
        get => _box;
        init => (_box, _solid) = (value, null);
    }

    /// <summary>Whether it is a point and not a block. Does not make a shape to find out.</summary>
    public bool IsPoint => _solid == null && _box == null;

    /// <summary>What it means to the game, or null.</summary>
    public EntityClass? Role
    {
        get;
        init;
    }

    public bool IsHidden
    {
        get;
        init;
    }

    /// <summary>It stands for a prefab that cannot be shown. It is drawn, but it is not a part of the level.</summary>
    public bool IsPlaceholder
    {
        get;
        init;
    }

    /// <summary>The box around it, in the space of <see cref="Pose" />.</summary>
    public LevelBounds? Bounds()
    {
        return IsPoint ? new LevelBounds(Pose.Position, Pose.Position)
            : _box != null ? LevelBounds.Around(_box.Bounds.Corners().Select(corner => Pose.ToWorld(corner).ToVector3()))
            : LevelBounds.Around(Solid!.Vertices.Select(vertex => Pose.ToWorld(vertex.Position).ToVector3()));
    }

    /// <summary>The same piece when everything around the origin becomes larger or smaller.</summary>
    /// <param name="factor">How much, along each axis.</param>
    public LevelPiece Stretched(Vector3 factor)
    {
        var place = Pose with { Position = Stretch(Pose.Position).ToVector3() };
        var solid = Solid;
        if (solid != null)
        {
            (solid, place) = solid.Map(Pose, Stretch, factor.X * factor.Y * factor.Z < 0);
        }

        return this with { Solid = solid, Pose = place, TexturePose = TexturePose == Pose ? place : TexturePose };

        Double3 Stretch(Double3 point)
        {
            return new Double3(point.X * factor.X, point.Y * factor.Y, point.Z * factor.Z);
        }
    }

    internal LevelPiece In(string copy, Pose pose)
    {
        return this with { Name = $"{copy}/{Name}", Pose = pose.ToWorld(Pose) };
    }
}

/// <summary>A box that stands with the middle of its underside on the origin.</summary>
/// <remarks>A tree has a thousand of them, hardly two alike. So this is only its size, and the corners and sides come when they are needed.</remarks>
public sealed class PieceBox(Vector3 size, string material)
{
    private Solid? _solid;

    public Vector3 Size => size;

    public string Material => material;

    public LevelBounds Bounds => new(new Vector3(-size.X / 2, 0, -size.Z / 2), new Vector3(size.X / 2, size.Y, size.Z / 2));

    public Solid Solid => _solid ??= PrefabContent.Box(Bounds, material);
}

/// <summary>
///     What is in a prefab, read from its file once and shared by all copies. Or why it cannot be shown, with a placeholder.
/// </summary>
/// <remarks>
///     It never changes: when the file does, <see cref="IPrefabs" /> makes a new one. So the same object means the same content. Several
///     threads may read it once <see cref="Pieces" /> has been asked for, see <see cref="LevelDocument.CopyToRead" />.
/// </remarks>
public sealed class PrefabContent
{
    /// <summary>What the block that stands for a missing prefab is made of.</summary>
    public const string PlaceholderMaterial = "missing prefab";

    private const int MostUnusedSizes = 16;

    private readonly PrefabContent? _original;
    private readonly Func<ImmutableArray<LevelPiece>>? _make;
    private readonly Vector3 _factor = Vector3.One;
    private readonly Dictionary<PrefabLink, PrefabContent> _sizes = [];
    private ImmutableArray<LevelPiece> _pieces;
    private IReadOnlyList<string>? _problems;

    /// <param name="path">The file.</param>
    /// <param name="fingerprint">What was in the file, as a short text; empty when there is none.</param>
    /// <param name="source">What was in the file, as a level of its own.</param>
    /// <param name="links">See <see cref="Links" />.</param>
    /// <param name="weight">See <see cref="Weight" />.</param>
    public PrefabContent(string path, string fingerprint, LevelDocument source, ImmutableArray<string> links, long weight)
    {
        (Path, Fingerprint, Source, Links, Weight) = (path, fingerprint, source, links, weight);
    }

    /// <param name="path">The file.</param>
    /// <param name="fingerprint">What was in the file, as a short text; empty when there is none.</param>
    /// <param name="links">See <see cref="Links" />.</param>
    /// <param name="problem">Why it cannot be shown.</param>
    public PrefabContent(string path, string fingerprint, ImmutableArray<string> links, string problem)
    {
        (Path, Fingerprint, Links, Problem, Weight) = (path, fingerprint, links, problem, 1);
        _pieces = [new LevelPiece(StableId.None, "placeholder", Placeholder(), Pose.Identity, Pose.Identity) { IsPlaceholder = true }];
    }

    /// <summary>What a living object has grown into. There is no file and no level behind it.</summary>
    internal PrefabContent(ImmutableArray<LevelPiece> pieces, IReadOnlyList<string> problems)
    {
        (Path, Fingerprint, Links, Weight, _pieces, _problems) = ("", "", [], pieces.Length, pieces, problems);
    }

    /// <summary>What a repeat shows. All pieces one by one are only wanted by some, so they are made when somebody asks.</summary>
    internal PrefabContent(Func<ImmutableArray<LevelPiece>> pieces, long weight, IReadOnlyList<string> problems)
    {
        (Path, Fingerprint, Links, Weight, _make, _problems) = ("", "", [], weight, pieces, problems);
    }

    /// <summary>What there is where somebody has removed a piece of a living object.</summary>
    internal static PrefabContent Nothing
    {
        get;
    } = new([], []);

    private PrefabContent(PrefabContent original, Vector3 factor) : this(original.Path, original.Fingerprint, original.Source!, original.Links, original.Weight)
    {
        (_original, _factor) = (original, factor);
    }

    public string Path
    {
        get;
    }

    public string Fingerprint
    {
        get;
    }

    /// <summary>The prefabs directly inside, by path.</summary>
    public ImmutableArray<string> Links
    {
        get;
    }

    /// <summary>The prefab as a level, to copy objects from. Do not change it. Null when it cannot be shown.</summary>
    public LevelDocument? Source
    {
        get;
    }

    /// <summary>Whether something in it, or in a prefab in it, is alive.</summary>
    public bool HasLiving => Source is { } source && (source.Growths.HasAny || Links.Any(link => source.Prefabs.Contents.GetValueOrDefault(link)?.HasLiving == true));

    /// <summary>The version of what lives in it when this was put together. With another one it looks different.</summary>
    public long GrowthVersion
    {
        get;
        init;
    }

    /// <summary>Why the prefab cannot be shown, as a sentence, or null.</summary>
    public string? Problem
    {
        get;
    }

    /// <summary>How much there is to draw, with what is in prefabs inside of it: 1 per object, and 1 more for every 100 corners.</summary>
    public long Weight
    {
        get;
    }

    /// <summary><see cref="Problem" />, or those of the prefabs inside this one.</summary>
    public IReadOnlyList<string> Problems => _problems ??= Problem != null ? [Problem]
        : [.. Source!.PrefabProblems().Select(item => item.Problem).Distinct()];

    /// <summary>Everything in it, relative to the prefab's origin, in this size.</summary>
    public ImmutableArray<LevelPiece> Pieces
    {
        get
        {
            // Not before somebody looks: of a prefab that is only used inside others, nobody may ever do.
            if (_pieces.IsDefault)
            {
                _pieces = _make != null ? _make()
                    : _original != null
                    ? [.. _original.Pieces.Select(piece => piece.Stretched(_factor))]
                    : [.. Source!.Objects().SelectMany(entity => Source.IsHidden(entity)
                        ? Source.PiecesOf(entity, true).Select(piece => piece with { IsHidden = true })
                        : Source.PiecesOf(entity, true))];
            }

            return _pieces;
        }
    }

    /// <summary>The same content in another size. All copies of that size get the same object.</summary>
    public PrefabContent InSize(Vector3 factor)
    {
        if (Problem != null || _original != null || Exact.Same(factor, Vector3.One))
        {
            return this;
        }

        var key = new PrefabLink(Path, factor);
        lock (_sizes)
        {
            if (!_sizes.TryGetValue(key, out var sized))
            {
                _sizes.Add(key, sized = new PrefabContent(this, factor));
            }

            return sized;
        }
    }

    /// <summary>Forgets sizes that no copy has any more. Dragging a handle makes a new one on every frame.</summary>
    /// <param name="used">Every link in the level.</param>
    public void KeepSizes(IReadOnlySet<PrefabLink> used)
    {
        lock (_sizes)
        {
            if (_sizes.Count > MostUnusedSizes)
            {
                foreach (var size in _sizes.Keys.Where(size => !used.Contains(size)).ToList())
                {
                    _sizes.Remove(size);
                }
            }
        }
    }

    // A cube of a metre that stands where the prefab would. Its material has a colour that nobody overlooks.
    private static Solid Placeholder()
    {
        return Box(new LevelBounds(new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 1, 0.5f)), PlaceholderMaterial);
    }

    internal static Solid Box(LevelBounds box, string material)
    {
        var builder = new SolidBuilder { Material = material };
        var c = box.Corners().Select(corner => builder.AddVertex(corner)).ToArray();
        foreach (var side in (int[][])[[0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5], [0, 2, 3, 1], [4, 5, 7, 6]])
        {
            builder.AddFace(side.Select(corner => c[corner]).ToArray());
        }

        return builder.Build();
    }
}
