//
// Loose.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;
using Fluint.Layer.Values;

namespace Fluint.Layer.Machines;

/// <summary>
///     The object, or everything in the group, is loose: while the level runs it falls, collides, stacks and topples. What is not marked stands
///     still and is what loose things fall on.
/// </summary>
/// <remarks>
///     <para>The nearest mark counts: a loose cup in a loose cupboard is a thing of its own.</para>
///     <para>What a joint moves falls only as its joint lets it, such as a pendulum. Then everything that is joined with it feels its weight too.</para>
///     <para>How heavy something is, how it slides and how it bounces are values of its material, see <see cref="Levels.Materials.MaterialMatter" />.</para>
/// </remarks>
/// <param name="Apart">For a group: its objects are not held together, and each falls for itself.</param>
[Component("fluint.loose")]
public readonly record struct Loose(
    [property: Value("The objects of the group are not held together: each falls for itself. Otherwise the group is one piece.", Title = "Falls apart")] bool Apart = false) : IItemPart
{
    string IItemPart.Title => "Loose";

    string IItemPart.About => "It falls and collides while the level plays.";

    bool IItemPart.Fits(IItem item)
    {
        return item.Size != Vector3.Zero || item.TryGet<GroupMarker>(out _) || item.TryGet<PrefabLink>(out _);
    }
}
