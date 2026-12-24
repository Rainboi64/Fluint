//
// Whereabouts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Commands;

/// <summary>Where somebody points, for an agent that is told "make this one higher".</summary>
/// <param name="Object">The name of what is there.</param>
/// <param name="View">The view they point in, or null for an agent, which needs none.</param>
/// <param name="Unknown">In a flat view: the axis nobody can tell, because the view looks along it. The number for it means nothing.</param>
internal sealed record Pointing(Vector3 At, string? Object, LevelView? View, LevelAxis? Unknown, string? Note, double SecondsAgo)
{
    public static Pointing? Of(LevelWork? work, LevelDocument level)
    {
        if (work?.Pointer is not { } pointer)
        {
            return null;
        }

        var there = level.Registry.TryGetEntity(pointer.Object, out var entity) ? level.NameOf(entity) : null;
        return new Pointing(Whereabouts.Round(pointer.Position), there, pointer.View, pointer.View switch
        {
            LevelView.Top => LevelAxis.Y,
            LevelView.Front => LevelAxis.Z,
            LevelView.Side => LevelAxis.X,
            _ => null
        }, pointer.Note.Length > 0 ? pointer.Note : null, Math.Round((LevelWork.Now - pointer.Time) / 1000.0, 1));
    }

    public override string ToString()
    {
        var unknown = Unknown is { } axis ? $" ({axis.ToString().ToLowerInvariant()} is unknown)" : "";
        var view = View is { } from ? $" in the {Whereabouts.NameOf(from)} view" : "";
        return string.Create(CultureInfo.InvariantCulture,
            $" Pointed at {(Object == null ? "" : $"{Object}, ")}{Whereabouts.Text(At)}{unknown}{view} {SecondsAgo:0} s ago{(Note == null ? "" : $": \"{Note}\"")}.");
    }
}

/// <summary>What the person at the screen sees in the view they used last.</summary>
/// <param name="From">Where the 3D camera is. Null for a flat view, which has no such place.</param>
/// <param name="At">What is in the middle.</param>
/// <param name="Width">How many metres a flat view shows from left to right.</param>
internal sealed record Looking(LevelView View, Vector3? From, Vector3 At, float? Width)
{
    public static Looking? Of(LevelSession session, MapState map)
    {
        if (!map.IsOpen || session.Kind != LevelUserKind.Person || session.User != map.User
            || !session.Cameras.TryGetValue(MapView.NameOf(map.ActiveView), out var camera))
        {
            return null;
        }

        return Of(map.ActiveView, camera, map.Panes.TryGetValue(map.ActiveView, out var pane) ? pane.Size.X : null);
    }

    /// <summary>What somebody in another program sees. How large their view is, nobody here knows.</summary>
    public static Looking? Of(LevelPresence presence)
    {
        var view = Enum.GetValues<LevelView>().Cast<LevelView?>().FirstOrDefault(view => MapView.NameOf(view!.Value) == presence.View);
        return view is { } known ? Of(known, presence.Camera, null) : null;
    }

    private static Looking Of(LevelView view, LevelCamera camera, float? size)
    {
        var target = Whereabouts.Round(camera.Target);
        return view == LevelView.Perspective
            ? new Looking(view, Whereabouts.Round(camera.Position), target, null)
            : new Looking(view, null, target, size is { } points ? MathF.Round(points * camera.Zoom, 2) : null);
    }

    public override string ToString()
    {
        return $" Looks at {Whereabouts.Text(At)}{(From is { } from ? $" from {Whereabouts.Text(from)}" : "")} in the {Whereabouts.NameOf(View)} view.";
    }
}

internal static class Whereabouts
{
    /// <summary>To the millimetre. A mouse is not more exact than that, and every digit is read by somebody.</summary>
    public static Vector3 Round(Vector3 place)
    {
        return new Vector3(MathF.Round(place.X, 3), MathF.Round(place.Y, 3), MathF.Round(place.Z, 3));
    }

    public static string Text(Vector3 place)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{place.X:0.##} {place.Y:0.##} {place.Z:0.##}");
    }

    public static string NameOf(LevelView view)
    {
        return view == LevelView.Perspective ? "3D" : view.ToString().ToLowerInvariant();
    }
}
