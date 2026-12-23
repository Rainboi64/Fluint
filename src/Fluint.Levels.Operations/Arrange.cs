//
// Arrange.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Changes where objects are filed: name, group, layer, visibility. Only what is given changes.</summary>
public sealed record ArrangeRequest
{
    [Description("Names or ids; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("A new name. Only for a single object.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Name or id of the group to move them into, created when there is none with that name; \"\" takes them out of their group.")]
    public string? Group
    {
        get;
        init;
    }

    [Description("Name or id of the layer to put them on; \"\" takes them off their layer.")]
    public string? Layer
    {
        get;
        init;
    }

    [Description("true hides them in views and exports, false shows them.")]
    public bool? Hidden
    {
        get;
        init;
    }
}

public sealed class Arrange : LevelOperation<ArrangeRequest>
{
    public override string Name => "arrange";

    public override string Description =>
        "Changes the name, group, layer or visibility of objects. Only the parameters that are given have an effect.";

    protected override void Execute(ArrangeRequest request, IEditContext context)
    {
        var document = context.Document;
        var objects = context.FindAll(request.Objects);
        if (request.Name != null)
        {
            if (objects.Count > 1)
            {
                throw new LevelEditException("name_taken", $"{objects.Count} objects cannot all have the same name.",
                    "Give a name for one object at a time.");
            }

            context.Rename(objects[0], request.Name);
        }

        foreach (var entity in objects)
        {
            if (request.Group == "")
            {
                context.Remove<GroupMember>(entity);
            }
            else if (request.Group != null && document.KindOf(entity) == LevelObjectKind.Layer)
            {
                throw new LevelEditException("not_groupable", $"{document.NameOf(entity)} is a layer and cannot be in a group.");
            }
            else
            {
                context.PutInGroup(entity, request.Group);
            }

            if (request.Layer == "")
            {
                context.Remove<OnLayer>(entity);
            }
            else if (request.Layer != null)
            {
                var layer = context.Find(request.Layer);
                if (document.KindOf(layer) != LevelObjectKind.Layer || layer == entity)
                {
                    throw new LevelEditException("not_a_layer", $"{document.NameOf(entity)} cannot be put on {document.NameOf(layer)}.",
                        "Create a layer with create_layer.");
                }

                context.Set(entity, new OnLayer(document.IdOf(layer)));
            }

            if (request.Hidden == true)
            {
                context.Set(entity, new HiddenMarker());
            }
            else if (request.Hidden == false)
            {
                context.Remove<HiddenMarker>(entity);
            }
        }
    }
}
