//
// AddScript.cs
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

/// <summary>Gives objects a script.</summary>
public sealed record AddScriptRequest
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

    [Description("Values for its settings, such as {\"Speed\":2}. One that points at something has the name of it: {\"Steering\":\"front-hinge\"}. The others have their defaults.")]
    public PropertyMap Settings
    {
        get;
        init;
    } = PropertyMap.Empty;
}

public sealed class AddScript(ILevelScripts? scripts = null) : LevelOperation<AddScriptRequest>
{
    public override string Name => "add_script";

    public override string Description =>
        "Gives objects a script that runs while the level plays (machine-play, machine-run). The script knows its object without a wire. An object can have several, also the same one twice. A script on something in a prefab runs in every copy, each with its own variables.";

    protected override void Execute(AddScriptRequest request, IEditContext context)
    {
        var path = ScriptFiles.PathFor(request.Script);
        var settings = ScriptEdits.Pointed(context, request.Settings, ScriptEdits.PointsIn(ScriptEdits.Need(scripts), path));
        foreach (var problem in scripts!.Check(path, settings).Where(problem => problem.IsError).Take(1))
        {
            context.Warn($"{path} does not run yet: {problem.Message}{(problem.Hint == null ? "" : $" {problem.Hint}")}");
        }

        foreach (var entity in context.FindAll(request.Objects))
        {
            ScriptEdits.CheckKind(context.Document, entity);
            context.Document.Registry.TryGet<ObjectScripts>(entity, out var before);
            if (before.Items.Length >= ObjectScripts.Most)
            {
                throw new LevelEditException("too_many", $"{context.Document.NameOf(entity)} has {ObjectScripts.Most} scripts already, which is the most.", "One script can have several events.");
            }

            context.Set(entity, new ObjectScripts(before.Items.Add(new ObjectScript(path, settings))));
        }
    }
}
