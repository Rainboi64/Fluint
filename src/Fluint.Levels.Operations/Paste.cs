//
// Paste.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Levels.Operations;

/// <summary>Brings in objects that are written down as in a level file.</summary>
public sealed record PasteRequest
{
    [Description("The text of a level file, or of some of its lines after the first one: what was copied in a level.")]
    public required string Content
    {
        get;
        init;
    }

    [Description("How far from where they were, in metres.")]
    public Vector3 Offset
    {
        get;
        init;
    }
}

public sealed class Paste(ILevelDocuments? documents = null) : LevelOperation<PasteRequest>
{
    public override string Name => "paste";

    public override string Description =>
        "Brings in objects from the text of a level file, with new ids and free names. What belongs together stays together. Use it for what was copied in another level; duplicate is for copies inside of one.";

    protected override void Execute(PasteRequest request, IEditContext context)
    {
        var reader = documents ?? throw new LevelEditException("not_loaded", "No loaded module can read levels.");
        var source = reader.FromBytes(Encoding.UTF8.GetBytes(request.Content));
        var objects = source.Objects().Where(entity => source.KindOf(entity) != LevelObjectKind.Layer).ToList();
        if (objects.Count == 0)
        {
            throw new LevelEditException("nothing", "There is no object in that text.");
        }

        var (document, registry) = (context.Document, context.Document.Registry);
        var offset = context.Snap(request.Offset);
        var ids = new Dictionary<StableId, StableId>();
        foreach (var original in objects)
        {
            var entity = context.Create(context.FreeName(source.NameOf(original)), "part");
            var id = document.IdOf(entity);
            ids.Add(source.IdOf(original), id);
            foreach (var component in source.Registry.GetComponents(original))
            {
                if (component.Value is OnLayer on)
                {
                    if (registry.TryGetEntity(on.Layer, out _)) // Otherwise it is in the other level, and the layer in use here stays.
                    {
                        context.Set(entity, on);
                    }
                }
                else if (component.Value is not (ObjectName or GroupMember))
                {
                    registry.Apply(Change.ComponentAdded(id, component.TypeName, component.Value));
                }
            }

            if (registry.TryGet<Pose>(entity, out var pose))
            {
                context.Set(entity, pose with { Position = pose.Position + offset });
            }
        }

        // Only now, because something can come before what it belongs to.
        foreach (var original in objects)
        {
            registry.TryGetEntity(ids[source.IdOf(original)], out var entity);
            if (source.Registry.TryGet<GroupMember>(original, out var member) && ids.TryGetValue(member.Group, out var group))
            {
                context.Set(entity, new GroupMember(group));
            }

            context.MapOn(entity, ids);
            if (!HasEnds(entity))
            {
                context.Warn($"{document.NameOf(entity)} was left out, because what it is on was not copied.");
                context.Delete(entity);
            }
        }

        context.KeepTogether(ids);

        return;

        bool HasEnds(Entity entity)
        {
            return !(registry.TryGet<Joint>(entity, out var joint) && !(IsHere(joint.Part) && IsHere(joint.On)))
                && !(registry.TryGet<Dimension>(entity, out var dimension) && !(IsHere(dimension.From.Thing) && IsHere(dimension.To.Thing)));
        }

        bool IsHere(StableId id)
        {
            return id.IsNone || registry.TryGetEntity(id, out _);
        }
    }
}
