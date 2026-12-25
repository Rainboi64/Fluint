//
// MeasuringDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

/// <summary>A selected dimension in the panel "Details": what it shows, on what, and which part of the distance counts.</summary>
public sealed class DimensionDetails(IDimensions? dimensions = null, ILocalizationManager? texts = null) : IObjectDetails
{
    public bool Knows(LevelDocument document, Entity entity)
    {
        return dimensions != null && document.Registry.Has<Dimension>(entity);
    }

    public void Draw(IPanelUi ui, IMapContext context, Entity entity)
    {
        var document = context.Document;
        document.Registry.TryGet<Dimension>(entity, out var dimension);
        var reading = dimensions!.Read(document, dimension);
        if (reading.Value is { } value)
        {
            var number = Math.Round(value, 5).ToString("0.#####", CultureInfo.InvariantCulture);
            ui.Text(reading.Kind switch
            {
                DimensionKind.Angle => texts.Text("angle", "Angle: {0}°", number),
                DimensionKind.Circle when reading.IsRadius => texts.Text("radius", "Radius: {0} m", number),
                DimensionKind.Circle => texts.Text("diameter", "Diameter: {0} m", number),
                _ => texts.Text("distance", "Distance: {0} m", number)
            });
        }
        else
        {
            ui.Text(texts.Text("lost", "What it measured is gone. Drag its red dot to something else, or delete it."), ThemeColor.Problem);
        }

        var (from, to) = (NameOf(document, dimension.From), NameOf(document, dimension.To));
        ui.Text(dimension.From.Thing == dimension.To.Thing ? texts.Text("on", "On {0}", from) : texts.Text("between", "From {0} to {1}", from, to), ThemeColor.Muted);
        if (dimension.Kind == DimensionKind.Circle || reading.IsLost)
        {
            return;
        }

        // Along one axis only is for points. Asking for it at an edge would only be refused.
        var isPoints = dimension.Kind == DimensionKind.Distance && IsPoint(dimension.From) && IsPoint(dimension.To);
        var ways = Enum.GetValues<DimensionWay>().Where(way => isPoints || way is not (DimensionWay.X or DimensionWay.Y or DimensionWay.Z)).ToList();
        var names = ways.ConvertAll(way => texts.NameOf(way));
        var chosen = texts.NameOf(dimension.Way);
        var id = document.IdOf(entity).ToString();
        if (ui.Choice($"way.{id}", ref chosen, names, texts.Text("way", "Counts")) && names.IndexOf(chosen) is >= 0 and var index)
        {
            context.Ask(new { op = "set_dimension", dimension = id, way = ways[index] });
        }
    }

    private static bool IsPoint(in DimensionEnd end)
    {
        return end.Spot is MeasuredSpot.Point or MeasuredSpot.Corner or MeasuredSpot.Middle or MeasuredSpot.FaceCenter or MeasuredSpot.CircleCenter;
    }

    private string NameOf(LevelDocument document, in DimensionEnd end)
    {
        return end.Spot == MeasuredSpot.Lost ? "?" : document.Registry.TryGetEntity(end.Thing, out var entity) ? document.NameOf(entity) : texts.Text("place", "a place");
    }
}

/// <summary>A selected guide in the panel "Details": where it is and where it goes.</summary>
public sealed class GuideDetails(ILocalizationManager? texts = null) : IObjectDetails
{
    public bool Knows(LevelDocument document, Entity entity)
    {
        return document.Registry.Has<Guide>(entity);
    }

    public void Draw(IPanelUi ui, IMapContext context, Entity entity)
    {
        var document = context.Document;
        document.Registry.TryGet<Guide>(entity, out var guide);
        var along = document.PoseOf(entity).DirectionToWorld(new Double3(0, 1, 0)).ToVector3();
        var id = document.IdOf(entity).ToString();
        ui.Text(guide.IsPlane ? texts.Text("plane", "A plane to snap to. It is never in finished pictures or exports.") : texts.Text("line", "A line to snap to. It is never in finished pictures or exports."), ThemeColor.Muted);
        if (ui.Vector($"along.{id}", ref along, guide.IsPlane ? texts.Text("facing", "Looks to") : texts.Text("along", "Direction")) && along.Length() > 1e-4f)
        {
            context.Ask(new { op = "set_guide", guide = id, along });
        }
    }
}
