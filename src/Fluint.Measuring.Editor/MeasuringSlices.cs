//
// MeasuringSlices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

/// <summary>Measuring on the wheel, while nothing is selected. What the two tools have there while they are in the hand is the same for both.</summary>
public sealed class MeasuringSlices(ILocalizationManager? texts = null) : IMapSlices
{
    private const string DeletesGuides = "delete_guides";

    public IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheel wheel)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wheel);
        return wheel.Kind != MapWheelKind.Nothing ? [] : [Measure(context, texts) with { Place = WheelPlace.DownRight }, Guide(context, texts) with { Behind = MeasureTool.ToolId }];
    }

    internal static IReadOnlyList<WheelSlice> OfTool(IMapContext context, ILocalizationManager? texts)
    {
        var state = context.State;
        var slices = new List<WheelSlice>
        {
            Measure(context, texts) with { Place = WheelPlace.Up, IsSet = state.Tool == MeasureTool.ToolId }, Guide(context, texts) with { Place = WheelPlace.UpRight, IsSet = state.Tool == GuideTool.ToolId },
            new("dimensions", state.ShowsDimensions ? texts.Text("wheel.dimensions.off", "Hide sizes") : texts.Text("wheel.dimensions.on", "Show sizes"), Key.S, () => state.ShowsDimensions = !state.ShowsDimensions)
            {
                Place = WheelPlace.Right, Action = "map.dimensions"
            },
            new("guides", state.ShowsGuides ? texts.Text("wheel.guides.off", "Hide guides") : texts.Text("wheel.guides.on", "Show guides"), Key.H, () => state.ShowsGuides = !state.ShowsGuides)
            {
                Place = WheelPlace.DownRight, Action = "map.guides"
            }
        };
        if (context.Operations.Any(operation => operation.Name == DeletesGuides))
        {
            slices.Add(new WheelSlice("guides.delete", texts.Text("wheel.guides.delete", "Delete guides"), Key.X, () => context.Ask(new { op = DeletesGuides })) { Place = WheelPlace.Down, Action = "map.guides.delete" });
        }

        return slices;
    }

    private static WheelSlice Measure(IMapContext context, ILocalizationManager? texts)
    {
        return new WheelSlice(MeasureTool.ToolId, texts.Text("tool.measure", "Measure"), Key.D, () => context.State.Tool = MeasureTool.ToolId) { Action = $"map.tool.{MeasureTool.ToolId}" };
    }

    private static WheelSlice Guide(IMapContext context, ILocalizationManager? texts)
    {
        return new WheelSlice(GuideTool.ToolId, texts.Text("tool.guide", "Guide"), Key.Y, () => context.State.Tool = GuideTool.ToolId) { Action = $"map.tool.{GuideTool.ToolId}" };
    }
}
