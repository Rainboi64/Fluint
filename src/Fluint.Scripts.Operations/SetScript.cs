//
// SetScript.cs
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

/// <summary>Changes the settings of a script that objects have.</summary>
public sealed record SetScriptRequest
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

    [Description("Values to set, such as {\"Speed\":2}; the others stay.")]
    public PropertyMap Set
    {
        get;
        init;
    } = PropertyMap.Empty;

    [Description("Names of settings that go back to what the script says.")]
    public IReadOnlyList<string> Unset
    {
        get;
        init;
    } = [];
}

public sealed class SetScript(ILevelScripts? scripts = null) : LevelOperation<SetScriptRequest>
{
    public override string Name => "set_script";

    public override string Description => "Changes the settings of a script that objects have. While the level plays, the script begins anew with them.";

    protected override void Execute(SetScriptRequest request, IEditContext context)
    {
        var path = ScriptFiles.PathFor(request.Script);
        var set = ScriptEdits.Pointed(context, request.Set, ScriptEdits.PointsIn(ScriptEdits.Need(scripts), path));
        foreach (var entity in context.FindAll(request.Objects))
        {
            var at = ScriptEdits.Find(context.Document, entity, path, request.Number);
            context.Document.Registry.TryGet<ObjectScripts>(entity, out var before);
            var settings = ScriptEdits.Change(before.Items[at].Settings, set, request.Unset);
            ScriptEdits.Need(scripts).Check(path, settings);
            context.Set(entity, new ObjectScripts(before.Items.SetItem(at, before.Items[at] with { Settings = settings })));
        }
    }
}
