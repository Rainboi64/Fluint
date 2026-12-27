//
// Repairs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;

namespace Fluint.Levels.Checks;

/// <summary>For a solid whose faces look to the wrong side.</summary>
public sealed class TurnItOut : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["inside_out"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        yield return new LevelRepair("turn_out", new LocalText("repair.turn_out", "Turn it out"),
            LevelJson.Serialize(new { op = "turn_out", objects = new[] { finding.About[0].ToString() } }));
    }
}

/// <summary>For a solid that is open somewhere. The operation refuses an opening that is not plain, so then there is no button.</summary>
public sealed class CloseIt : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["open"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        yield return new LevelRepair("close", new LocalText("repair.close", "Close it"),
            LevelJson.Serialize(new { op = "close_solid", objects = new[] { finding.About[0].ToString() } }));
    }
}

/// <summary>For two equal objects in the same place. The newer one goes: something may hold on to the older one.</summary>
public sealed class RemoveOne : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["duplicate"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        // What is in a repeat is there many times. Removing one would remove all of them.
        if (finding.About is not [_, var newer] || !finding.About.All(IsOne))
        {
            yield break;
        }

        yield return new LevelRepair("remove_one", new LocalText("repair.remove_one", "Remove one"), LevelJson.Serialize(new { op = "delete", objects = new[] { newer.ToString() } }));
        yield break;

        bool IsOne(StableId id)
        {
            return document.Registry.TryGetEntity(id, out var entity) && document.KindOf(entity) is (LevelObjectKind.Solid or LevelObjectKind.Copy or LevelObjectKind.Entity)
                                                                      && document.Repeats.Around(entity) == null;
        }
    }
}
