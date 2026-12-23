//
// Block.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Blocks;

/// <summary>A building block while it is being put together: a group whose parts have the group's name in front.</summary>
/// <remarks>
///     The parts are made with other operations where one exists (<see cref="IEditContext.Do" />), so this module knows
///     nothing about how a box is made or a hole is cut, and gets better when those do.
/// </remarks>
internal sealed class Block
{
    private readonly IEditContext _context;
    private readonly string? _parent;

    private Block(IEditContext context, Entity group, string? parent)
    {
        _context = context;
        _parent = parent;
        Group = group;
        Name = context.Document.NameOf(group);
    }

    public Entity Group
    {
        get;
    }

    public string Name
    {
        get;
    }

    /// <param name="context">The edit.</param>
    /// <param name="name">What the caller wants to call it, or null.</param>
    /// <param name="group">The group the caller wants it in, or null.</param>
    /// <param name="beside">Something it belongs to, such as the door's wall: without a group given, it goes into that one's.</param>
    /// <param name="kind">Its name when none is given: <c>door</c>, or <c>house.door</c> in a group called house.</param>
    public static Block Start(IEditContext context, string? name, string? group, Entity? beside, string kind)
    {
        var document = context.Document;
        if (group == null && beside is { } neighbour && document.GroupOf(neighbour) is { } around)
        {
            group = document.NameOf(around);
        }

        var entity = context.Create(name ?? context.FreeName(string.IsNullOrEmpty(group) ? kind : $"{group}.{kind}"), kind);
        context.Set(entity, new GroupMarker());
        return new Block(context, entity, string.IsNullOrEmpty(group) ? null : group);
    }

    /// <summary>Puts the block into the group it belongs to. Last, because only then is it known that everything worked.</summary>
    public void Finish()
    {
        if (_parent != null)
        {
            _context.Do("arrange", new { Objects = new[] { Name }, Group = _parent });
        }
    }

    public Entity Add(string part, Solid shape)
    {
        // The builders in this module do not care which way round they wind; here all faces are made to look outwards.
        var entity = _context.CreateSolid($"{Name}.{part}", part, shape.SignedVolume() < 0 ? shape.Reversed(SolidOrientation.Outward) : shape);
        _context.Set(entity, new GroupMember(_context.Document.IdOf(Group)));
        return entity;
    }
}

internal static class Requirements
{
    /// <exception cref="LevelEditException">It is not in the range.</exception>
    public static void Check(string parameter, double value, double min, double max, string unit = " m")
    {
        if (!(value >= min && value <= max))
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"{parameter} is {value:0.####}{unit}."),
                FormattableString.Invariant($"Use {min:0.####} to {max:0.####}{unit}."));
        }
    }
}
