//
// MapFrame.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Levels.Commands;

[Command("map-frame", "Moves the cameras of the map editor on the screen so that objects fill the views. Good for showing the person something.",
    Access = CommandAccess.Write)]
public sealed class MapFrame(LevelWorkspace? workspace = null, ILevelEditor? editor = null) : MapCommand<MapFrame.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        LevelBounds? box = null;
        var chosen = arguments.Objects.Length == 0 ? [] : Need(editor).Find(Session, arguments.Objects);
        PointAt(chosen);
        foreach (var entity in chosen)
        {
            box = LevelBounds.Union(box, Level.BoundsOf(entity));
        }

        box ??= arguments.Objects.Length == 0 ? Level.Bounds() : null;
        if (box is not { } bounds)
        {
            throw new LevelEditException("nothing_to_show", "There is nothing with a place in the level to show.");
        }

        foreach (var kind in arguments.View is { } only ? [only] : Enum.GetValues<LevelView>())
        {
            Person.Cameras[MapView.NameOf(kind)] = ViewOf(kind).Framing(bounds);
        }

        return Answer(new { bounds.Min, bounds.Max }, $"Shows {bounds.Min} to {bounds.Max}.");
    }

    public sealed class Arguments
    {
        [Parameter("Names or ids. The whole level when left out.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("Only move this view.")]
        public LevelView? View
        {
            get;
            init;
        }
    }
}
