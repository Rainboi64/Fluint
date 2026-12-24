//
// Delete.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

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
        var gone = chosen.Where(entity => document.KindOf(entity) is not (LevelObjectKind.Layer or LevelObjectKind.Piece))
            .SelectMany(entity => document.AllMembersOf(entity).Prepend(entity)).ToHashSet();
        context.DeleteJointsOf(gone, (joint, _) => gone.Contains(joint));
        foreach (var entity in chosen)
        {
            if (document.KindOf(entity) == LevelObjectKind.Layer)
            {
                foreach (var member in document.Objects().Where(member => document.LayerOf(member) == entity))
                {
                    context.Remove<OnLayer>(member);
                }
            }

            // The living object that it is in can be gone already, and so can a joint.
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
}
