//
// OpeningChoice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Editor.Map;

/// <summary>Lets the person say that the level opens with what a 3D view shows now, see <see cref="OpeningView" />.</summary>
internal sealed class OpeningChoice(MapController map)
{
    /// <summary>Whether there is a 3D view to take it from.</summary>
    public bool IsPossible => Now() != null;

    /// <summary>Whether the level opens with exactly what the view shows now.</summary>
    public bool IsThis => Now() is { } now && map.Document.OpeningView == now;

    /// <summary>The level opens with this view, or no longer with its own when it is this one already.</summary>
    public void Toggle()
    {
        if (IsThis)
        {
            map.ExecuteJson(LevelJson.Serialize(new { op = "set_opening_view", view = false }));
        }
        else if (Now() is { } now)
        {
            map.ExecuteJson(LevelJson.Serialize(new { op = "set_opening_view", position = now.Position, target = now.Target, angle = now.Angle, look = now.Look }));
        }
    }

    // The 3D view that was used last, or the first one.
    private OpeningView? Now()
    {
        var views = map.State.Views.Keys.Where(view => map.State.DirectionOf(view) == LevelView.Perspective).OrderBy(view => view != map.State.ActiveView);
        return views.FirstOrDefault() is { } view && map.Session.Cameras.TryGetValue(view, out var camera)
            ? new OpeningView(camera.Position, camera.Target, camera.Zoom, map.State.LookOf(view))
            : null;
    }
}
