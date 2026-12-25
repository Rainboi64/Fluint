//
// MapCut.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Levels.Commands;

[Command("map-cut", "Cuts a view of the map editor on the screen open with a plane, so that one sees inside: a floor plan, or a section through a machine. What is in front of the plane is gone from the picture and from clicks. " +
                    "It belongs to the view like its look, and the level stays as it is. Without a direction it says where the views are cut.",
    Access = CommandAccess.Write)]
public sealed class MapCut(LevelWorkspace? workspace = null, IPanelLayout? layout = null) : MapViewCommand<MapCut.Arguments>(workspace, layout)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.Across is { } across)
        {
            var view = ViewOf(arguments.View == null ? Map.ActiveView : FindView(arguments.View));
            var section = Wanted(across, arguments, view);
            Change(arguments.View, before => before with { Section = section });
        }
        else if (arguments.At != null || arguments.Flip)
        {
            Change(arguments.View, before => before with { Section = Moved(before.Section, arguments) });
        }

        var views = Map.Views.Where(view => arguments.View == null || view.Key == FindView(arguments.View)).Select(view => new
        {
            View = view.Key, Direction = LevelViews.NameOf(view.Value.Direction), Cut = view.Value.Section is { } section ? Described(section) : null, view.Value.Section?.Normal, view.Value.Section?.Position
        }).ToList();
        return Answer(new { Views = views }, string.Join('\n', views.Select(view => $"{view.View} {view.Direction}: {(view.Cut == null ? "not cut" : $"cut at {view.Cut}")}")));
    }

    /// <summary>Where a plane is, and which side is gone.</summary>
    internal static string Described(ViewSection section)
    {
        return section.Axis is { } axis
            ? string.Create(CultureInfo.InvariantCulture, $"{"xyz"[(int)axis]} = {section.Position:0.###} m, {(section.Normal[(int)axis] > 0 ? "more" : "less")} is cut away")
            : string.Create(CultureInfo.InvariantCulture, $"{section.Distance:0.###} m in the direction ({section.Normal.X:0.###}, {section.Normal.Y:0.###}, {section.Normal.Z:0.###}), and what is farther is cut away");
    }

    private ViewSection? Wanted(string across, Arguments arguments, MapView view)
    {
        if (string.Equals(across, "off", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        Vector3 normal;
        if (across.Length == 1 && "xyz".IndexOf(char.ToLowerInvariant(across[0])) is >= 0 and var axis)
        {
            // The side of whoever looks at it is cut away.
            normal = Vector3.Zero;
            normal[axis] = view.Forward[axis] > 0 ? -1 : 1;
        }
        else if (across.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries) is [var x, var y, var z] && Number(x) is { } right && Number(y) is { } up && Number(z) is { } back
                 && new Vector3(right, up, back) is var direction && direction.Length() > 1e-6f)
        {
            normal = Vector3.Normalize(direction);
        }
        else
        {
            throw new LevelEditException("unknown_direction", $"\"{across}\" is no direction.", "Say x, y or z, a direction such as \"1 1 0\", or off.");
        }

        var middle = Person.SelectedObjects().Select(Level.BoundsOf).OfType<LevelBounds>().Aggregate((LevelBounds?)null, (sum, box) => LevelBounds.Union(sum, box)) ?? Level.Bounds();
        var section = ViewSection.Through(middle?.Center ?? Vector3.Zero, normal);
        section = arguments.At is { } at ? section.At(at) : section;
        return arguments.Flip ? section.Flipped : section;

        static float? Number(string text)
        {
            return float.TryParse(text, CultureInfo.InvariantCulture, out var number) && float.IsFinite(number) ? number : null;
        }
    }

    private static ViewSection? Moved(ViewSection? before, Arguments arguments)
    {
        var section = before ?? throw new LevelEditException("not_cut", "This view is not cut.", "Say across which axis, for example map-cut --across y --at 1.5.");
        section = arguments.At is { } at ? section.At(at) : section;
        return arguments.Flip ? section.Flipped : section;
    }

    public sealed class Arguments
    {
        [Parameter("Which view. When left out, the one that the mouse was in last. " + ViewHelp)]
        public string? View
        {
            get;
            init;
        }

        [Parameter("x, y or z: the axis that the plane is across, so y makes a floor plan. Or the direction in which everything is cut away, such as \"1 1 0\" for a face that is askew. off: the view is whole again. When left out, a plane that is there stays, or is moved.")]
        public string? Across
        {
            get;
            init;
        }

        [Parameter("Where: the coordinate on that axis in metres, or how far from the zero point in that direction. When left out, through the middle of your selection, or of the level.")]
        public float? At
        {
            get;
            init;
        }

        [Parameter("Whether the other side is cut away.")]
        public bool Flip
        {
            get;
            init;
        }
    }
}
