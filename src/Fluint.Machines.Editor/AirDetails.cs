//
// AirDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>The air of the level, in the panel "Details" while nothing is selected. Only in a level where something could feel it.</summary>
public sealed class AirDetails(ILocalizationManager? texts = null) : ILevelDetails
{
    public bool Knows(LevelDocument document)
    {
        foreach (var _ in document.Registry.View<Air>())
        {
            return true;
        }

        foreach (var _ in document.Registry.View<Loose>())
        {
            return true;
        }

        foreach (var _ in document.Registry.View<Joint>())
        {
            return true;
        }

        return false;
    }

    public void Draw(IPanelUi ui, IMapContext context)
    {
        var (air, has) = (context.Document.Air, context.Document.Air != null);
        if (ui.Checkbox("air", ref has, texts.Text("air", "Air"), texts.Text("air.hint", "What is loose, and every machine that feels its weight, is held back, carried and blown away by the air as its shape says. Without it everything falls as on the moon.")))
        {
            Set(context, ("air", has));
            return;
        }

        if (air is not { } now)
        {
            return;
        }

        var (density, speed, gust, every) = (now.Density, new Vector2(now.Wind.X, now.Wind.Z).Length(), now.Gust, now.Every);
        // As on a map: 0 is north and 90 east.
        var to = speed > 0 ? MathF.Round(MathF.Atan2(now.Wind.X, -now.Wind.Z) * 180 / MathF.PI, 3) : 90;
        if (ui.Number("air.density", ref density, 0.001f, 1000, texts.Text("air.density", "Thickness"), texts.Text("air.density.hint", "1.225 at the sea, 0.5 on a high mountain. Water has 1000."), 0.01f, "kg/m³"))
        {
            Set(context, ("density", density));
        }
        else if (ui.Number("air.wind", ref speed, 0, Air.FastestWind - now.Gust, texts.Text("air.wind", "Wind"), texts.Text("air.wind.hint", "How fast it blows, over the ground. 3 moves leaves, 10 moves trees, 25 is a storm."), 0.1f, "m/s"))
        {
            Set(context, ("wind", WindOf(speed, to, now.Wind.Y)));
        }
        else if (speed > 0 && ui.Number("air.to", ref to, -360, 360, texts.Text("air.to", "Blows to"), texts.Text("air.to.hint", "As on a map: 0 is north, 90 east, 180 south and 270 west."), 1f, "°"))
        {
            Set(context, ("wind", WindOf(speed, to, now.Wind.Y)));
        }
        else if (now.Wind != Vector3.Zero && ui.Number("air.gust", ref gust, 0, Air.FastestWind - now.Wind.Length(), texts.Text("air.gust", "Gusts"), texts.Text("air.gust.hint", "How much faster it blows at the height of a gust. 0 for a wind that is always the same."), 0.1f, "m/s"))
        {
            Set(context, ("gust", gust));
        }
        else if (now.Changes && ui.Number("air.every", ref every, 0.5f, 600, texts.Text("air.every", "A gust every"), texts.Text("air.every.hint", "The time from one gust to the next."), 0.1f, "s"))
        {
            Set(context, ("every", every));
        }
    }

    private static Vector3 WindOf(float speed, float to, float up)
    {
        var (sin, cos) = MathF.SinCos(to * MathF.PI / 180);
        return new Vector3(speed * sin, up, -speed * cos);
    }

    private static void Set(IMapContext context, (string Name, object Value) one)
    {
        context.ExecuteJson(LevelJson.Serialize(new Dictionary<string, object> { ["op"] = "set_air", [one.Name] = one.Value }));
    }
}
