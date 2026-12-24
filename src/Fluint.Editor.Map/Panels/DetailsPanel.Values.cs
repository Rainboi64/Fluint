//
// DetailsPanel.Values.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Editor.Map.Panels;

public sealed partial class DetailsPanel
{
    // One described value with the control that suits it. What comes back is the new value, or null when nobody has changed it.
    private object? DrawValue(IPanelUi ui, string id, string text, ValueInfo info, string? json)
    {
        var (label, hint) = (Text(text, info.Title), Text($"{text}.hint", info.Description));
        json ??= "null";
        switch (info.Kind)
        {
            case ValueKind.Number or ValueKind.WholeNumber:
                var number = float.TryParse(json, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
                return ui.Number(id, ref number, (float?)info.Min, (float?)info.Max, label, hint, (float?)info.Step, info.Unit)
                    ? Math.Round(number, info.Kind == ValueKind.WholeNumber ? 0 : 4) : null;
            case ValueKind.Truth:
                var isOn = json == "true";
                return ui.Checkbox(id, ref isOn, label, hint) ? isOn : null;
            case ValueKind.Color:
                var isColor = MaterialColor.TryParse(json.Trim('"'), out var known);
                var color = isColor ? ((uint)known.R << 16) | ((uint)known.G << 8) | known.B : 0xFFFFFFu;
                return ui.Color(id, ref color, label, hint) ? $"#{color:x6}" : null;
            default:
                var word = json.StartsWith('"') ? JsonSerializer.Deserialize<string>(json)! : "";
                return (info.Choices is { } choices ? ui.Choice(id, ref word, choices, label, placeholder: Text("details.none", "None"), hint: hint) : ui.TextField(id, ref word, label, hint: hint))
                    ? word : null;
        }
    }

    // What the class of an entity is known to have. The names of these values, so that they are not shown once more.
    private HashSet<string> DrawForm(IPanelUi ui, MapController map, string key, SceneObject item, EntityClass entity)
    {
        if (map.FormOf(entity.ClassName) is not { } form)
        {
            return [];
        }

        if (form.HasDirection)
        {
            DrawDirection(ui, map, key, map.Document.PoseOf(item.Entity));
        }

        var described = DescribedValues.Of(form.Values).Values;
        foreach (var info in described)
        {
            var json = entity.Properties[info.Name] is { } own ? info.Kind == ValueKind.Color ? EntityForm.ColorIn(own) : own : info.Default;
            if (DrawValue(ui, $"value.{key}.{info.Name}", $"entity.{form.ClassName}.{info.Name}", info, json) is { } value)
            {
                Begin(ui, info.Name);
                Drag(ui, map, new { op = "set_entity", objects = Selection, set = new Dictionary<string, object> { [info.Name] = value } });
            }
        }

        return [.. described.Select(info => info.Name)];
    }

    // As on a compass and a protractor. An entity looks to the north until it is turned.
    private void DrawDirection(IPanelUi ui, MapController map, string key, Pose pose)
    {
        var (compass, slope) = Angles(pose);
        var (nextCompass, nextSlope) = (compass, slope);
        var isTurned = ui.Number($"compass.{key}", ref nextCompass, -360, 720, Text("details.compass", "Looks to"),
            Text("details.compass.hint", "Where it looks or shines to, as on a compass: 0 is north, 90 is east."), 1, "°");
        isTurned |= ui.Number($"slope.{key}", ref nextSlope, -90, 90, Text("details.slope", "Slope"),
            Text("details.slope.hint", "How far up it looks: -90 is straight down, 0 is level."), 1, "°");
        if (!isTurned)
        {
            return;
        }

        // To the north, up or down there, and to where it should look.
        var (from, fromSlope) = Angles(Begin(ui, pose));
        var steps = new (string Axis, float Degrees)[] { ("y", from), ("x", nextSlope - fromSlope), ("y", -nextCompass) }.Where(step => step.Degrees != 0)
            .Select(step => new { op = "rotate", objects = Selection, axis = step.Axis, degrees = step.Degrees, pivot = pose.Position }).ToArray();
        if (steps.Length > 0)
        {
            Drag(ui, map, steps);
        }
    }

    private static (float Compass, float Slope) Angles(Pose pose)
    {
        var to = pose.DirectionToWorld(new Double3(0, 0, -1)).Normalized();
        var isUpright = Math.Abs(to.Y) > 0.99999;
        var compass = isUpright ? 0 : Math.Atan2(to.X, -to.Z) * 180 / Math.PI;
        return ((float)Math.Round(compass < -0.005 ? compass + 360 : compass, 2), (float)Math.Round(Math.Asin(Math.Clamp(to.Y, -1, 1)) * 180 / Math.PI, 2));
    }
}
