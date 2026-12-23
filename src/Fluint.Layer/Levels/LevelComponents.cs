//
// LevelComponents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Levels;

// The components a level is made of. An object is an entity in the document's registry; what it is follows from
// which of these it has. All of them are named, so they are saved, undone and later replicated, and all of them
// are plain immutable data defined in Fluint.Layer. Data of a module goes into EntityClass.Properties, never into
// a component type of its own: a document must stay whole when that module is replaced while it is open.

/// <summary>The readable name commands use, for example <c>wall-3</c>. Names are kept unique by the operations.</summary>
[Component("fluint.name")]
public readonly record struct ObjectName(string Value);

/// <summary>The object is a block with this shape. The vertices are relative to its <see cref="Pose" />.</summary>
[Component("fluint.solid")]
public readonly record struct SolidShape(Solid Solid);

/// <summary>
///     The object means something to the game: a light, a spawn point, a door. On an object without a shape it is a
///     point in space; on a solid it gives the block a role (a trigger, a moving platform).
/// </summary>
/// <param name="ClassName">What kind of thing it is, for example <c>light</c>. The game decides what it knows.</param>
/// <param name="Properties">Its settings. See <see cref="PropertyMap" />.</param>
[Component("fluint.entity")]
public readonly record struct EntityClass(string ClassName, PropertyMap Properties);

/// <summary>The object is a group: it has no shape and holds the objects whose <see cref="GroupMember" /> names it.</summary>
[Component("fluint.group")]
public readonly record struct GroupMarker;

/// <summary>
///     The object is inside a group. If the group no longer exists (another user deleted it), the object counts as
///     being at the top level.
/// </summary>
[Component("fluint.member")]
public readonly record struct GroupMember(StableId Group);

/// <summary>The object is a layer: a named set of objects, across groups, that can be hidden together.</summary>
[Component("fluint.layer")]
public readonly record struct LayerMarker;

/// <summary>The object is on a layer. A layer that no longer exists counts as "no layer".</summary>
[Component("fluint.on-layer")]
public readonly record struct OnLayer(StableId Layer);

/// <summary>Hidden in views and left out of exports. On a group or layer it hides everything in it.</summary>
[Component("fluint.hidden")]
public readonly record struct HiddenMarker;

/// <summary>
///     How a material looks, as set by somebody. It is stored on an entity of its own, one per material, so that undo,
///     saving and several users work as for everything else.
/// </summary>
/// <param name="Material">The material's name.</param>
/// <param name="Color">As <c>#rrggbb</c>.</param>
[Component("fluint.material")]
public readonly record struct MaterialLook(string Material, string Color);

/// <summary>
///     Components read from a project file whose type this program does not know, for example because a newer
///     version wrote them. Kept as the text that was read and written back unchanged under their own names.
/// </summary>
[Component("fluint.unknown")]
public readonly record struct UnknownComponents(PropertyMap Values);

/// <summary>What an object is, decided by its components.</summary>
public enum LevelObjectKind
{
    Solid,
    Entity,
    Group,
    Layer,

    /// <summary>Not a thing in the level but what is known about a material. <see cref="LevelDocument.Objects" /> leaves it out.</summary>
    Material,

    /// <summary>It has none of the components that would say, for example because they were removed by hand.</summary>
    Other
}
