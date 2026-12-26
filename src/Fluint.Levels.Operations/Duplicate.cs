//
// Duplicate.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Copies objects. Groups are copied with everything in them.</summary>
public sealed record DuplicateRequest
{
    [Description("Names or ids of objects or groups; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("How far each copy is from the one before it, in metres.")]
    public Vector3 Offset
    {
        get;
        init;
    }

    [Description("Number of copies, 1 to 1000.")]
    public int Count
    {
        get;
        init;
    } = 1;
}

public sealed class Duplicate : LevelOperation<DuplicateRequest>
{
    public override string Name => "duplicate";

    public override string Description =>
        "Copies objects one or more times, each copy at an offset from the last. Good for rows of pillars.";

    protected override void Execute(DuplicateRequest request, IEditContext context)
    {
        OperationHelpers.CheckRange("count", request.Count, 1, 1000);
        var offset = context.Snap(request.Offset);
        var document = context.Document;
        var chosen = context.FindAll(request.Objects);

        // An object that is inside a chosen group is copied with it.
        var inside = chosen.SelectMany(document.AllMembersOf).ToHashSet();
        context.RefusePieces(chosen.Where(entity => !inside.Contains(entity)));
        var copies = Enumerable.Range(0, request.Count).Select(_ => new Dictionary<StableId, StableId>()).ToArray();
        foreach (var original in chosen.Where(entity => !inside.Contains(entity)))
        {
            for (var i = 1; i <= request.Count; i++)
            {
                CopyWithMembers(context, original, offset * i, copies[i - 1]);
            }
        }

        // Only now, because something can come before what it grows on.
        foreach (var ids in copies)
        {
            foreach (var copy in ids.Values)
            {
                if (document.Registry.TryGetEntity(copy, out var entity))
                {
                    context.MapOn(entity, ids);
                }
            }

            context.KeepTogether(ids);
        }
    }

    private static void CopyWithMembers(IEditContext context, Entity original, Vector3 offset, Dictionary<StableId, StableId> ids)
    {
        var document = context.Document;
        var oldName = document.NameOf(original);
        var newName = context.FreeName(oldName);
        foreach (var entity in document.AllMembersOf(original).Prepend(original))
        {
            // hall.north in a copy of hall called hall-1 becomes hall-1.north.
            var name = document.NameOf(entity);
            name = entity == original ? newName
                : LevelNames.InStep(name, oldName, newName) ?? name;
            var copy = context.Copy(entity, context.FreeName(name));
            ids.Add(document.IdOf(entity), document.IdOf(copy));
            if (document.Registry.TryGet<Pose>(copy, out var pose))
            {
                context.Set(copy, pose with { Position = pose.Position + offset });
            }

            // Groups come before their members, so the new group's id is known.
            if (document.Registry.TryGet<GroupMember>(copy, out var member) && ids.TryGetValue(member.Group, out var group))
            {
                context.Set(copy, new GroupMember(group));
            }
        }
    }
}
