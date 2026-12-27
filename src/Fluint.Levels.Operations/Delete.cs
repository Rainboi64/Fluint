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
        "Deletes objects. A group is deleted with everything in it.";

    protected override void Execute(DeleteRequest request, IEditContext context)
    {
        var document = context.Document;
        foreach (var entity in context.FindAll(request.Objects))
        {
            if (document.KindOf(entity) == LevelObjectKind.Layer)
            {
                foreach (var member in document.Objects().Where(member => document.LayerOf(member) == entity))
                {
                    context.Remove<OnLayer>(member);
                }
            }

            // The group that it was in can be gone already.
            if (document.Registry.IsAlive(entity))
            {
                context.Delete(entity);
            }
        }
    }
}
