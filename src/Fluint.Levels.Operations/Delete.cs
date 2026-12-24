//
// Delete.cs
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

/// <summary>Deletes objects. Deleting a group deletes everything in it; deleting a layer keeps its objects.</summary>
public sealed record DeleteRequest
{
    [Description("Names or ids; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }
}

public sealed class Delete : LevelOperation<DeleteRequest>
{
    public override string Name => "delete";

    public override string Description =>
        "Deletes objects. A group is deleted with everything in it. A changed piece of a living object is removed with all that grows on it and stays away; deleting it once more brings it back.";

    protected override void Execute(DeleteRequest request, IEditContext context)
    {
        var document = context.Document;
        var chosen = context.FindAll(request.Objects);
        DeleteJointsOn(context, chosen);
        foreach (var entity in chosen)
        {
            if (document.KindOf(entity) == LevelObjectKind.Layer)
            {
                foreach (var member in document.Objects().Where(member => document.LayerOf(member) == entity))
                {
                    context.Remove<OnLayer>(member);
                }
            }

            // The living object that it is in can be gone already.
            if (!document.Registry.IsAlive(entity))
            {
                continue;
            }

            // Its object only says what is different about the piece. Without it, the piece would be back.
            if (document.Growths.TryGetPiece(entity, out _, out _) && document.Registry.TryGet<ByHand>(entity, out var by) && !by.IsRemoved)
            {
                context.Set(entity, by with { IsRemoved = true });
                continue;
            }

            if (document.Registry.Has<ByHand>(entity))
            {
                context.BringBack(entity);
                continue;
            }

            context.Delete(entity);
        }
    }

    // A joint goes with its part by itself. One on which another part moves would hold on to nothing.
    private static void DeleteJointsOn(IEditContext context, IReadOnlyList<Entity> chosen)
    {
        var document = context.Document;
        var joints = document.Objects().Where(document.Registry.Has<Joint>).ToList();
        if (joints.Count == 0)
        {
            return;
        }

        var gone = chosen.Where(entity => document.KindOf(entity) is not (LevelObjectKind.Layer or LevelObjectKind.Piece))
            .SelectMany(entity => document.AllMembersOf(entity).Prepend(entity)).Select(document.IdOf).ToHashSet();
        foreach (var entity in joints)
        {
            document.Registry.TryGet<Joint>(entity, out var joint);
            if (gone.Contains(joint.On) && !gone.Contains(joint.Part) && !chosen.Contains(entity))
            {
                context.Warn($"The joint {document.NameOf(entity)} was deleted too, because it was on something that is gone.");
                context.Delete(entity);
            }
        }
    }
}
