//
// Group.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;

namespace Fluint.Levels.Operations;

/// <summary>Puts objects into a new group.</summary>
public sealed record GroupRequest
{
    [Description("Names or ids of objects or groups; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The group's name. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }
}

public sealed class Group : LevelOperation<GroupRequest>
{
    public override string Name => "group";

    public override string Description =>
        "Puts objects into a new group, so that they can be named, moved and exported together.";

    protected override void Execute(GroupRequest request, IEditContext context)
    {
        var document = context.Document;
        var chosen = context.FindAll(request.Objects);
        var inside = chosen.SelectMany(document.AllMembersOf).ToHashSet();
        var members = chosen.Where(entity => !inside.Contains(entity)).ToList();
        if (members.Find(entity => document.KindOf(entity) == LevelObjectKind.Layer) is { IsNull: false } layer)
        {
            throw new LevelEditException("not_groupable", $"{document.NameOf(layer)} is a layer and cannot be in a group.");
        }

        context.RefusePieces(members);
        var group = context.Create(request.Name, "group");
        context.Set(group, new GroupMarker());

        // Grouping things that are together in a group makes a group inside that one.
        var outer = members.Select(document.GroupOf).Distinct().ToList();
        if (outer is [{ } common])
        {
            context.Set(group, new GroupMember(document.IdOf(common)));
        }

        foreach (var entity in members)
        {
            context.Set(entity, new GroupMember(document.IdOf(group)));
        }
    }
}

/// <summary>Removes groups and keeps what was in them.</summary>
public sealed record UngroupRequest
{
    [Description("Names or ids of groups.")]
    public required IReadOnlyList<string> Groups
    {
        get;
        init;
    }
}

public sealed class Ungroup : LevelOperation<UngroupRequest>
{
    public override string Name => "ungroup";

    public override string Description =>
        "Removes groups and keeps their members, which move to the group around it or to the top level. Of a repeat only the first stays; make_plain keeps all.";

    protected override void Execute(UngroupRequest request, IEditContext context)
    {
        var document = context.Document;
        foreach (var group in context.FindAll(request.Groups))
        {
            if (document.KindOf(group) == LevelObjectKind.Copy)
            {
                throw LevelPrefabs.RefuseInside(document, group);
            }

            if (document.KindOf(group) is not (LevelObjectKind.Group or LevelObjectKind.Repeat))
            {
                throw new LevelEditException("not_a_group", $"{document.NameOf(group)} is not a group.");
            }

            context.DeleteJointsOf([group]);
            var outer = document.GroupOf(group);
            var isLoose = document.Registry.TryGet<Loose>(group, out var mark);
            foreach (var member in document.MembersOf(group))
            {
                // What fell with the group still falls.
                if (isLoose && document.MarkFor(member, mark) is { } own)
                {
                    context.Set(member, own);
                }

                if (outer is { } around)
                {
                    context.Set(member, new GroupMember(document.IdOf(around)));
                }
                else
                {
                    context.Remove<GroupMember>(member);
                }
            }

            context.Delete(group);
        }
    }
}
