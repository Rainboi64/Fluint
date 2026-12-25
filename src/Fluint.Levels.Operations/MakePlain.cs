//
// MakePlain.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Turns living objects and repeats into normal ones.</summary>
public sealed record MakePlainRequest
{
    [Description("Names or ids of living objects or repeats. A group stands for those in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }
}

public sealed class MakePlain(IPrefabs prefabs) : LevelOperation<MakePlainRequest>
{
    public override string Name => "make_plain";

    public override string Description =>
        "Turns living objects into normal blocks and copies of prefabs that can be edited one by one. Each becomes a group with the same name and no longer grows. Waits until they are fully grown. A repeat becomes a group too, with a normal copy of the first for each of the others.";

    protected override void Execute(MakePlainRequest request, IEditContext context)
    {
        var document = context.Document;
        var repeats = context.FindRepeats(request.Objects);
        var repeated = repeats.SelectMany(document.AllMembersOf).ToHashSet();
        var things = repeats.Count == 0 ? context.FindAllLiving(request.Objects) : [.. context.FindMembers(request.Objects).Where(document.Registry.Has<Grown>).Where(thing => !repeated.Contains(thing))];
        prefabs.Update(document, TimeSpan.MaxValue);
        foreach (var repeat in repeats)
        {
            PlainRepeats.Convert(context, repeat);
        }

        foreach (var thing in things)
        {
            Convert(context, thing);
        }
    }

    private static void Convert(IEditContext context, Entity thing)
    {
        var document = context.Document;
        var registry = document.Registry;
        var (id, name) = (document.IdOf(thing), document.NameOf(thing));
        var growth = document.Growths.Of(id);
        if (growth.Problem != null || growth.Progress < 1)
        {
            throw new LevelEditException("not_grown", $"{name} cannot become normal objects. {growth.Problem ?? "It is still growing."}", "Bring the script or the settings in order first.");
        }

        if (document.Prefabs.Excess.TryGetValue(id, out var excess))
        {
            throw new LevelEditException("too_large", $"{name} cannot become normal objects. {excess}");
        }

        if (growth.Lost.Count > 0)
        {
            context.Warn($"{document.Growths.LostText(thing) ?? $"{name}: {growth.Lost.Count} changes by hand had no piece any more."} Normal objects cannot remember that, so it is gone.");
        }

        // All of this needs the recipe and the changes by hand, so nothing of them may be gone before it is known.
        var changed = document.MembersOf(thing).Where(registry.Has<ByHand>).ToList();
        var stay = changed.Where(entity => registry.TryGet<ByHand>(entity, out var by) && document.Growths.ChangeOf(id, by.Piece) == entity && context.Materialise(entity)).ToHashSet();
        var pieces = stay.Prepend(thing).SelectMany(entity => document.Growths.PiecesWith(entity).Select(piece => piece with { Pose = document.PoseOf(entity).ToWorld(piece.Pose) })).ToList();
        foreach (var entity in changed)
        {
            if (stay.Contains(entity))
            {
                context.Remove<ByHand>(entity);
            }
            else
            {
                context.Delete(entity);
            }
        }

        var isOnLayer = registry.TryGet<OnLayer>(thing, out var layer);
        var isHidden = registry.Has<HiddenMarker>(thing);
        context.Remove<Grown>(thing);
        context.Remove<GrownFrom>(thing);
        context.Remove<GrownOn>(thing);
        context.Remove<GrownOnGone>(thing);
        context.Remove<Pose>(thing);
        context.Set(thing, new GroupMarker());
        foreach (var piece in pieces)
        {
            var entity = context.Create(context.FreeName(Living.NameOf(name, piece.Name)), "piece");
            context.Set(entity, new GroupMember(id));
            context.Set(entity, piece.Pose);
            context.SetForm(entity, piece);
            if (isOnLayer)
            {
                context.Set(entity, layer);
            }
            else
            {
                context.Remove<OnLayer>(entity);
            }

            if (isHidden)
            {
                context.Set(entity, new HiddenMarker());
            }
        }
    }
}
