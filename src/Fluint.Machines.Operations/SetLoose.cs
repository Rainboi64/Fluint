//
// SetLoose.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Operations;

/// <summary>Says what falls when the level runs.</summary>
public sealed record SetLooseRequest
{
    [Description("Names or ids of blocks, copies, groups or living things; \"@selection\" for what is selected. A group is marked itself, and not what is in it.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("false takes the mark away, so that it stands still again.")]
    public bool Loose
    {
        get;
        init;
    } = true;

    [Description("For a group: true lets every object in it fall by itself, like the bricks of a wall; false makes it one piece. Left out, it stays as it is, and a new mark makes one piece.")]
    public bool? Apart
    {
        get;
        init;
    }
}

public sealed class SetLoose : LevelOperation<SetLooseRequest>
{
    public override string Name => "set_loose";

    public override string Description =>
        "Marks objects as loose: when the level runs (machine-play, machine-run) they fall, collide, stack and topple. Everything else stands still. A part that a joint moves stays joined, but its machine moves by its weight, like a pendulum. Mark what carries a machine, such as the body that wheels turn on, and the whole machine is free: it falls, tips and rolls with everything that is joined to it, as long as no joint holds it to the level. How heavy, rough and bouncy they are comes from their materials.";

    protected override void Execute(SetLooseRequest request, IEditContext context)
    {
        var document = context.Document;
        foreach (var entity in context.FindAll(request.Objects))
        {
            var (kind, name) = (document.KindOf(entity), document.NameOf(entity));
            if (kind == LevelObjectKind.Piece || document.Registry.Has<ByHand>(entity))
            {
                throw LevelPrefabs.RefuseInside(document, entity);
            }

            if (!request.Loose)
            {
                context.Remove<Loose>(entity);
                continue;
            }

            if (kind is not (LevelObjectKind.Solid or LevelObjectKind.Copy or LevelObjectKind.Group or LevelObjectKind.Repeat or LevelObjectKind.Living))
            {
                throw new LevelEditException("cannot_fall", $"{name} has no shape that could fall.", "Name a block, a copy, a group or something living.");
            }

            if (request.Apart == true && kind is not (LevelObjectKind.Group or LevelObjectKind.Repeat))
            {
                throw new LevelEditException("not_a_group", $"{name} is one piece, so it cannot fall apart.", "Only a group can. detach_copy makes one from a copy.");
            }

            document.Registry.TryGet<Loose>(entity, out var before);
            context.Set(entity, new Loose(request.Apart ?? before.Apart));
            foreach (var row in document.Registry.View<Joint>())
            {
                if (row.Item1.Carries && row.Item1.Part == document.IdOf(entity))
                {
                    context.Warn($"The joint {document.NameOf(row.Entity)} moves {name}, so it stays joined. Its whole machine feels its weight now: joints in it that have no motor give way.");
                }
            }
        }
    }
}
