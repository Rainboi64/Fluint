//
// DetailsPanel.Hole.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Text.Json.Nodes;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

// A picked hole: it can be repeated, and as long as nothing else was done the numbers of that can be changed.
public sealed partial class DetailsPanel
{
    private static void Numbers(IPanelUi ui, MapController map, RepeatHolesTool tool, RepeatHolesRequest request)
    {
        ui.Text(map.Texts.Text("repeat.hole.newest", "These holes were just made. Their numbers can be changed until you do something else."), ThemeColor.Muted);
        switch (request.Kind)
        {
            case RepeatKind.Row:
                Count("count", map.Texts.Text("repeat.count", "How many"), request.Count, count => request with { Count = count });
                if (request.Step is { } step && step.Length() is > 0 and var length && ui.Number("hole.distance", ref length, 0.001f, null, map.Texts.Text("repeat.distance", "Distance"),
                        map.Texts.Text("repeat.distance.hint", "From one to the next."), 0.01f, "m"))
                {
                    Change(map, tool, request with { Step = step * (length / step.Length()) });
                }

                break;
            case RepeatKind.Grid:
                Count("count", "x", request.Count, count => request with { Count = count });
                Count("count_y", "y", request.CountY, count => request with { CountY = count });
                Count("count_z", "z", request.CountZ, count => request with { CountZ = count });
                if (request.Step is { } sides && ui.Vector("hole.step", ref sides, map.Texts.Text("repeat.distances", "Distances"), unit: "m"))
                {
                    Change(map, tool, request with { Step = sides });
                }

                break;
            case RepeatKind.Around:
                Count("count", map.Texts.Text("repeat.count", "How many"), request.Count, count => request with { Count = count });
                var angle = request.Angle ?? 360;
                if (ui.Number("hole.angle", ref angle, -360, 360, map.Texts.Text("repeat.angle", "Angle"), map.Texts.Text("repeat.angle.hint", "From the first to the last. 360 is a full circle."), 1, "°"))
                {
                    Change(map, tool, request with { Angle = angle });
                }

                Place(map.Texts.Text("repeat.axis_at", "Axis at"));
                break;
            default:
                Place(map.Texts.Text("repeat.mirror_at", "Mirror at"));
                break;
        }

        void Count(string name, string label, int? now, Func<int, RepeatHolesRequest> with)
        {
            var count = now ?? 1;
            if (ui.Number($"hole.{name}", ref count, 1, Repeat.Most, label, null, 1))
            {
                Change(map, tool, with(count));
            }
        }

        void Place(string label)
        {
            if (request.At is { } at && ui.Vector("hole.at", ref at, label, unit: "m"))
            {
                Change(map, tool, request with { At = at });
            }
        }
    }

    /// <summary>Makes the newest holes again with other numbers. It stays the same undo step. False when that cannot be; then nothing has changed.</summary>
    internal static bool Change(MapController map, RepeatHolesTool tool, RepeatHolesRequest changed)
    {
        var result = map.Editor.Amend(map.Session, JsonOf(changed));
        map.Say(result.Error?.Message ?? result.Warnings.FirstOrDefault() ?? "", !result.Ok);
        if (result.Ok)
        {
            tool.Newest = map.Session.History.Undo.LastOrDefault() is { } step ? (step, changed) : null;
        }

        return result.Ok;
    }

    private static string JsonOf(RepeatHolesRequest request)
    {
        var all = JsonNode.Parse(LevelJson.Serialize(request))!.AsObject();
        all["op"] = RepeatHolesTool.HolesId;
        return all.ToJsonString();
    }

    private static void DrawHole(IPanelUi ui, MapController map)
    {
        if (map.Tools.OfType<RepeatHolesTool>().FirstOrDefault() is not { } tool)
        {
            return;
        }

        var isNewest = tool.Newest is { } newest && ReferenceEquals(map.Session.History.Undo.LastOrDefault(), newest.Step)
                                                 && map.Session.Selection.Objects is [var block] && newest.Request.Object == block.ToString();
        var hole = RepeatHolesTool.HoleOf(map);
        if (!isNewest && hole == null)
        {
            return;
        }

        ui.Heading(map.Texts.Text("repeat.hole", "Hole"));
        if (isNewest)
        {
            Numbers(ui, map, tool, tool.Newest!.Value.Request);
        }

        if (hole != null && ui.Button("hole.repeat", map.Texts.Text("repeat.hole.button", "Repeat this hole"), hint: map.Keys.NameOf(MapKeys.ToolAction(tool.Id))))
        {
            map.Choose(tool);
        }
    }
}
