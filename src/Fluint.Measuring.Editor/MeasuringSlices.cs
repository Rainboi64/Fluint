//
// MeasuringSlices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

/// <summary>Measuring on the wheel, where it is while nothing is selected.</summary>
public sealed class MeasuringSlices(ILocalizationManager? texts = null) : IMapSlices
{
    public IReadOnlyList<WheelSlice> Of(IMapContext context)
    {
        return context.Session.Selection.Objects.Length > 0 ? []
            : [new WheelSlice(MeasureTool.ToolId, WheelPlace.UpLeft, texts.Text("tool.measure", "Measure"), () => context.State.Tool = MeasureTool.ToolId)];
    }
}
