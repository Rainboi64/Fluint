//
// MapLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;

namespace Fluint.Levels.Commands;

[Command("map-look", "How the views of the map editor on the screen draw the level: with materials, as lines, see-through and so on. Lists all looks, and changes that of one view.",
    Access = CommandAccess.Write)]
public sealed class MapLook(ModulePacket packet, LevelWorkspace? workspace = null) : MapCommand<MapLook.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var map = Map;
        // Asked for now and not in the constructor: looks come and go with their modules.
        var looks = ViewLooks.Among(packet.GetInstances());
        if (arguments.Look is { } wanted)
        {
            var look = looks.FirstOrDefault(look => string.Equals(look.Name, wanted, StringComparison.OrdinalIgnoreCase))
                       ?? throw new LevelEditException("unknown_look", $"There is no look \"{wanted}\".", $"There are {string.Join(", ", looks.Select(look => look.Name))}.");
            map.Looks[MapView.NameOf(arguments.View ?? map.ActiveView)] = look.Name;
        }

        var views = Enum.GetValues<LevelView>().Where(view => arguments.View == null || view == arguments.View)
            .Select(view => new { View = view, Look = map.LookOf(view) }).ToList();
        var known = looks.Select(look => new
        {
            look.Name, look.About.Title, look.About.Description, Problem = map.LookProblems.GetValueOrDefault(look.Name)
        }).ToList();
        return Answer(new { Views = views, Looks = known },
            $"{string.Join(", ", views.Select(view => $"{view.View}: {view.Look}"))}.\n"
            + string.Join('\n', known.Select(look => $"  {look.Name}: {look.Description}{(look.Problem == null ? "" : $" It does not work: {look.Problem}")}")));
    }

    public sealed class Arguments
    {
        [Parameter("Which view. When left out, a look goes to the view that the mouse was in last.")]
        public LevelView? View
        {
            get;
            init;
        }

        [Parameter("The name of the look. When left out, nothing changes.")]
        public string? Look
        {
            get;
            init;
        }
    }
}
