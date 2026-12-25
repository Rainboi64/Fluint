//
// LooseDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>Whether the selected object is loose, in the panel "Details".</summary>
public sealed class LooseDetails(ILocalizationManager? texts = null) : IObjectDetails
{
    public bool Knows(LevelDocument document, Entity entity)
    {
        return document.KindOf(entity) is LevelObjectKind.Solid or LevelObjectKind.Copy or LevelObjectKind.Group or LevelObjectKind.Repeat or LevelObjectKind.Living;
    }

    public void Draw(IPanelUi ui, IMapContext context, Entity entity)
    {
        var (document, id) = (context.Document, context.Document.IdOf(entity).ToString());
        var isLoose = document.Registry.TryGet<Loose>(entity, out var mark);
        if (!isLoose && LooseAround(document, entity) is { } around)
        {
            ui.Text(texts.Text("loose.around", "Loose together with {0}", document.NameOf(around)), ThemeColor.Muted);
        }

        if (ui.Checkbox($"loose.{id}", ref isLoose, texts.Text("loose", "Loose"), texts.Text("loose.hint", "It falls when the level runs, and can be pushed over. What is not loose stands still. A part of a machine stays in its joints, and its whole machine feels its weight. What carries a machine, like the body that wheels turn on, takes all of it along: then the machine is free, and falls and rolls as a whole.")))
        {
            context.ExecuteJson(LevelJson.Serialize(new { op = "set_loose", objects = new[] { id }, loose = isLoose }));
            return;
        }

        var isApart = mark.Apart;
        if (isLoose && document.KindOf(entity) is LevelObjectKind.Group or LevelObjectKind.Repeat
                    && ui.Checkbox($"apart.{id}", ref isApart, texts.Text("apart", "Falls apart"), texts.Text("apart.hint", "Every object in the group falls by itself, like the bricks of a wall. Otherwise the group is one piece.")))
        {
            context.ExecuteJson(LevelJson.Serialize(new { op = "set_loose", objects = new[] { id }, apart = isApart }));
        }
    }

    private static Entity? LooseAround(LevelDocument document, Entity entity)
    {
        for (var i = 0; i < 64 && document.GroupOf(entity) is { } group; i++)
        {
            if (document.Registry.Has<Loose>(group))
            {
                return group;
            }

            entity = group;
        }

        return null;
    }
}
