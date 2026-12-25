//
// RemoveScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Operations;

/// <summary>Takes a script away from objects.</summary>
public sealed record RemoveScriptRequest
{
    [Description("Names or ids of blocks, entities, groups, copies of prefabs or living things; \"@selection\" for what is selected. A group is meant itself, and not what is in it.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The script: \"door\" is scripts/door.script.")]
    public required string Script
    {
        get;
        init;
    }

    [Description("Which one, when an object has the script more than once: 1 is the first.")]
    public int? Number
    {
        get;
        init;
    }
}

public sealed class RemoveScript : LevelOperation<RemoveScriptRequest>
{
    public override string Name => "remove_script";

    public override string Description => "Takes a script away from objects. The file stays.";

    protected override void Execute(RemoveScriptRequest request, IEditContext context)
    {
        foreach (var entity in context.FindAll(request.Objects))
        {
            var at = ScriptEdits.Find(context.Document, entity, ScriptFiles.PathFor(request.Script), request.Number);
            context.Document.Registry.TryGet<ObjectScripts>(entity, out var before);
            if (before.Items.Length == 1)
            {
                context.Remove<ObjectScripts>(entity);
            }
            else
            {
                context.Set(entity, new ObjectScripts(before.Items.RemoveAt(at)));
            }
        }
    }
}
