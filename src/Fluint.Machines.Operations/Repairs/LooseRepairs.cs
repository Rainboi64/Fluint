//
// LooseRepairs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Operations.Repairs;

/// <summary>Lets what carries a machine fall and roll with everything that is joined to it, or holds it.</summary>
public sealed class SetFree : ILevelRepair
{
    // A group that reaches so much deeper than the wheels has the ground in it.
    private const float Deeper = 0.02f;

    public IReadOnlyCollection<string> Codes => ["stands_still", "nothing_holds"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        if (finding.About is not [var id, ..] || !document.Registry.TryGetEntity(id, out var body))
        {
            yield break;
        }

        // What is drawn around the body belongs to it too, as with the tool Loose. But not the ground, when all of it is one group.
        var lowest = finding.About.Skip(1).Select(joint => BottomOf(document.Registry.TryGetEntity(joint, out var entity) && document.Registry.TryGet<Joint>(entity, out var its) ? its.Part : StableId.None)).DefaultIfEmpty(0).Min();
        foreach (var thing in PartChoice.Around(document, body).AsEnumerable().Reverse().Where(thing => thing == body || BottomOf(document.IdOf(thing)) >= lowest - Deeper))
        {
            yield return new LevelRepair("set_free", new LocalText("repair.set_free", "Set it free"), LevelJson.Serialize(new { op = "set_loose", objects = new[] { document.IdOf(thing).ToString() } }));
        }

        if (finding.Code == "nothing_holds")
        {
            yield return new LevelRepair("hold", new LocalText("repair.hold", "Hold it"), LevelJson.Serialize(new { op = "create_joint", kind = "fixed", part = id.ToString() }));
        }

        float BottomOf(StableId what)
        {
            return document.Registry.TryGetEntity(what, out var entity) && document.BoundsOf(entity) is { } bounds ? bounds.Min.Y : float.PositiveInfinity;
        }
    }
}

/// <summary>Takes the mark from what cannot fall.</summary>
public sealed class LetItStand : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["no_volume"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        // The mark may be on a group around it, where it is right for the others.
        if (finding.About is [var id] && document.Registry.TryGetEntity(id, out var entity) && document.Registry.Has<Loose>(entity))
        {
            yield return new LevelRepair("let_stand", new LocalText("repair.let_stand", "Let it stand"), LevelJson.Serialize(new { op = "set_loose", objects = new[] { id.ToString() }, loose = false }));
        }
    }
}

/// <summary>Makes normal objects of a repeat, so that each can fall for itself.</summary>
public sealed class MakePlainToFall : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["partly_loose_repeat", "repeat_in_pieces"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        yield return new LevelRepair("make_plain", new LocalText("repair.make_plain", "Make normal objects"), LevelJson.Serialize(new { op = "make_plain", objects = finding.About.Select(id => id.ToString()).ToArray() }));
    }
}
