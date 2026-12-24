//
// OpenViews.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Ui;

/// <summary>Keeps the views of the editor and the layout of the person the same: which there are comes from the layout, and where their cameras are goes into it.</summary>
/// <remarks>
///     A camera belongs to a level, and <see cref="LevelSession.Cameras" /> has it. But the person wants to find it again tomorrow, and in a
///     workspace they have saved, so every copy also notes it, with the level that it was in. A note is used when it is there before the
///     editor has written it: after the start, in another workspace, and in the second half of a view that was divided.
/// </remarks>
internal sealed class OpenViews(MapController map, IPanelLayout layout)
{
    // What was noted last for every view, and what that says.
    private readonly Dictionary<string, (JsonElement? Note, LevelDocument Document, LevelCamera? Camera)> _noted = [];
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

        foreach (var id in views.Keys)
        {
            Follow(id);
        }
    }

    private void Follow(string id)
    {
        var panel = MapViews.PanelOf(id);
        var (cameras, note) = (map.Session.Cameras, layout.NoteOf(panel));
        var isKnown = _noted.TryGetValue(id, out var last);
        if (note is { } now && (!isKnown || last.Note is not { } before || !JsonElement.DeepEquals(now, before)))
        {
            if (Read(now) is { } camera)
            {
                cameras[id] = camera;
                _noted[id] = (now, map.Document, camera);
                return;
            }
        }

        var current = cameras.TryGetValue(id, out var there) ? there : (LevelCamera?)null;
        if (isKnown && ReferenceEquals(last.Document, map.Document) && last.Camera == current && (note != null || current == null))
        {
            return;
        }

        var written = current is { } moved ? Write(moved) : note;
        if (current != null)
        {
            layout.Note(panel, written);
        }

        _noted[id] = (written, map.Document, current);
    }

    private JsonElement Write(LevelCamera camera)
    {
        return JsonSerializer.SerializeToElement(new Noted(NameOf(map.Document), camera.View is { } view ? LevelViews.NameOf(view) : null,
            [camera.Position.X, camera.Position.Y, camera.Position.Z, camera.Target.X, camera.Target.Y, camera.Target.Z, camera.Zoom]));
    }

    // Null when it is about another level, or not to be understood.
    private LevelCamera? Read(JsonElement note)
    {
        try
        {
            return note.Deserialize<Noted>() is { Camera: [var x, var y, var z, var a, var b, var c, var zoom] } noted && noted.Level == NameOf(map.Document) && zoom > 0
                ? new LevelCamera(new Vector3(x, y, z), new Vector3(a, b, c), zoom) { View = LevelViews.TryParse(noted.View, out var view) ? view : null }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A level without a file is another one every time.
    private static string NameOf(LevelDocument document)
    {
        return document.Path ?? $"new {System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(document)} of {Environment.ProcessId}";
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
