//
// OpenViews.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Ui;

/// <summary>Keeps the views of the editor and the layout of the person the same: which there are comes from the layout, and where their cameras are goes into it.</summary>
/// <remarks>
///     A camera belongs to a level, and <see cref="LevelSession.Cameras" /> has it. But the person wants to find it again tomorrow, and in a
///     workspace they have saved, so every copy also notes it, for the levels it was in last. A note is used when it is not the one the
///     editor has written: after the start, in another workspace, and in the second half of a view that was divided.
/// </remarks>
internal sealed class OpenViews(MapController map, IPanelLayout layout)
{
    // For so many levels a view knows where it was.
    private const int MostLevels = 8;

    private const string Unsaved = "new:";

    private static string ThisTime => $":{Environment.ProcessId}";

    // What was noted last for every view, and what that says.
    private readonly Dictionary<string, (JsonElement? Note, LevelDocument Document, string? Path, LevelCamera? Camera)> _noted = [];
    private int _version = -1;

    /// <summary>Call it once per frame, before anything asks for a view.</summary>
    public void Update()
    {
        var views = map.State.Views;
        if (layout.Version != _version)
        {
            _version = layout.Version;
            views.Clear();
            foreach (var panel in OpenIn(layout.Arrangement))
            {
                if (MapViews.ViewIn(panel) is { } id)
                {
                    views[id] = MapViews.From(layout.StateOf(panel));
                }
            }

            foreach (var gone in _noted.Keys.Where(id => !views.ContainsKey(id)).ToList())
            {
                _noted.Remove(gone);
            }
        }

        if (map.State.Stage != null)
        {
            return; // Nobody wants to find the way back to an example.
        }

        foreach (var id in views.Keys)
        {
            Follow(id);
        }
    }

    /// <summary>Where a view was in the level that is open now, as far as its note knows.</summary>
    public LevelCamera? CameraOf(string id)
    {
        return CameraIn(Read(layout.NoteOf(MapViews.PanelOf(id))));
    }

    /// <summary>The space of all views that are side by side in the window, or null when there is none.</summary>
    public (Vector2 Position, Vector2 Size)? Space()
    {
        var panes = FrontOf(layout.Arrangement.Main).Select(MapViews.ViewIn).OfType<string>().Where(map.State.Panes.ContainsKey).Select(id => map.State.Panes[id]).ToList();
        if (panes.Count == 0)
        {
            return null;
        }

        var from = panes.Select(pane => pane.Position).Aggregate(Vector2.Min);
        return (from, panes.Select(pane => pane.Position + pane.Size).Aggregate(Vector2.Max) - from);

        static IEnumerable<string> FrontOf(PanelArea? area)
        {
            return area switch
            {
                PanelTabs { Panels: [var first, ..] } tabs => [tabs.Front ?? first],
                PanelSplit split => FrontOf(split.First).Concat(FrontOf(split.Second)),
                _ => []
            };
        }
    }

    private void Follow(string id)
    {
        var panel = MapViews.PanelOf(id);
        var (cameras, note) = (map.Session.Cameras, layout.NoteOf(panel));
        var isKnown = _noted.TryGetValue(id, out var last);
        var isWritten = isKnown && (note, last.Note) is ({ } now, { } before) && JsonElement.DeepEquals(now, before);
        if (note != null && !isWritten && CameraIn(Read(note)) is { } camera)
        {
            cameras[id] = camera;
        }

        LevelCamera? current = cameras.TryGetValue(id, out var there) ? there : null;
        if (isWritten && ReferenceEquals(last.Document, map.Document) && last.Path == map.Document.Path && last.Camera == current)
        {
            return;
        }

        if (current is { } moved)
        {
            layout.Note(panel, With(Read(note), moved));
            note = layout.NoteOf(panel);
        }

        _noted[id] = (note, map.Document, map.Document.Path, current);
    }

    // The newest level first. Those without a file are gone when the program ends.
    private JsonElement With(IEnumerable<Noted> known, LevelCamera camera)
    {
        var level = NameOf(map.Document);
        return JsonSerializer.SerializeToElement(known.Where(noted => noted.Level != level && (!noted.Level.StartsWith(Unsaved) || noted.Level.EndsWith(ThisTime)))
            .Prepend(new Noted(level, camera.View is { } view ? LevelViews.NameOf(view) : null,
                [camera.Position.X, camera.Position.Y, camera.Position.Z, camera.Target.X, camera.Target.Y, camera.Target.Z, camera.Zoom])).Take(MostLevels));
    }

    private LevelCamera? CameraIn(IEnumerable<Noted> known)
    {
        var level = NameOf(map.Document);
        return known.FirstOrDefault(noted => noted.Level == level) is { Camera: [var x, var y, var z, var a, var b, var c, > 0 and var zoom] } found
            ? new LevelCamera(new Vector3(x, y, z), new Vector3(a, b, c), zoom) { View = LevelViews.TryParse(found.View, out var view) ? view : null }
            : null;
    }

    // Whatever is not to be understood is as good as nothing.
    private static IEnumerable<Noted> Read(JsonElement? note)
    {
        try
        {
            return note?.Deserialize<Noted[]>()?.Where(noted => noted is { Level: not null, Camera: not null }).ToArray() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // A level without a file is another one every time.
    private static string NameOf(LevelDocument document)
    {
        return document.Path ?? $"{Unsaved}{RuntimeHelpers.GetHashCode(document)}{ThisTime}";
    }

    private static IEnumerable<string> OpenIn(PanelArrangement arrangement)
    {
        return arrangement.Floating.Select(floating => floating.Area).Prepend(arrangement.Main).SelectMany(In);

        static IEnumerable<string> In(PanelArea? area)
        {
            return area switch
            {
                PanelTabs tabs => tabs.Panels,
                PanelSplit split => In(split.First).Concat(In(split.Second)),
                _ => []
            };
        }
    }

    private sealed record Noted(string Level, string? View, float[] Camera);
}
