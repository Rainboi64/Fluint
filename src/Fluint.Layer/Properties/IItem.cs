//
// IItem.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Properties;

/// <summary>Something in a level that has properties: as it is in the level, see <see cref="LevelItem" />, or as it is now while the level plays, see <see cref="WorldObject" />.</summary>
public interface IItem
{
    string Name
    {
        get;
    }

    /// <summary>Where the middle of it is, or its origin when it has no shape.</summary>
    Pose Place
    {
        get;
    }

    /// <summary>Of the box around it, along its own axes. Zero when it has no shape.</summary>
    Vector3 Size
    {
        get;
    }

    /// <summary>Of its first face, or empty.</summary>
    string Material
    {
        get;
    }

    string Class
    {
        get;
    }

    PropertyMap Properties
    {
        get;
    }

    string Group
    {
        get;
    }

    bool IsHidden
    {
        get;
    }

    bool TryGet<T>(out T part) where T : struct;
}

/// <summary>Something in a level, or in the document of a prefab, as it is there.</summary>
public sealed class LevelItem(LevelDocument document, Entity entity) : IItem
{
    public LevelDocument Document => document;

    public Entity Entity => entity;

    private LevelBounds? Bounds => document.Registry.Has<Pose>(entity) ? document.BoundsOf(entity) : null;

    public string Name => document.NameOf(entity);

    public Pose Place
    {
        get
        {
            var own = document.PoseOf(entity);
            // A copy of a prefab is where its origin is.
            return document.Registry.Has<PrefabLink>(entity) || Bounds is not { } bounds ? own : new Pose(bounds.Center, own.Rotation);
        }
    }

    public Vector3 Size => document.TryGetSolid(entity, out var solid) ? LevelBounds.Around(solid.Vertices.Select(vertex => vertex.Position))?.Size ?? Vector3.Zero
        : document.Registry.Has<PrefabLink>(entity) && document.ContentOf(entity) is { } content ? content.Pieces.Where(piece => !piece.IsHidden).Aggregate((LevelBounds?)null, (box, piece) => LevelBounds.Union(box, piece.Bounds()))?.Size ?? Vector3.Zero
        : Vector3.Zero;

    public string Material => document.TryGetSolid(entity, out var solid) && solid.Faces.Length > 0 ? solid.Faces[0].Material : "";

    public string Class => document.Registry.TryGet<EntityClass>(entity, out var role) ? role.ClassName : "";

    public PropertyMap Properties => document.Registry.TryGet<EntityClass>(entity, out var role) ? role.Properties : PropertyMap.Empty;

    public string Group => document.GroupOf(entity) is { } group ? document.NameOf(group) : "";

    public bool IsHidden => document.Registry.Has<HiddenMarker>(entity);

    public bool TryGet<T>(out T part) where T : struct
    {
        return document.Registry.TryGet(entity, out part);
    }
}
