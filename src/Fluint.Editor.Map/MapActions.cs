//
// MapActions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map;

/// <summary>
///     What menus, buttons and shortcuts do. Everything that changes the level goes through the same operations that
///     commands use.
/// </summary>
public sealed class MapActions(MapController map)
{
    private const float SmallestGrid = 1 / 32f, LargestGrid = 16;

    private static readonly string[] Selection = ["@selection"];

    public bool HasSelection => map.Session.Selection.Objects.Any(id => map.Scene.Find(id) != null);

    public bool CanUndo => map.Session.History is { Undo.Count: > 0, Transaction: null };

    public bool CanRedo => map.Session.History is { Redo.Count: > 0, Transaction: null };

    // ---------------------------------------------------------------------------------------------------------
    // The level
    // ---------------------------------------------------------------------------------------------------------

    public void Undo()
    {
        if (CanUndo)
        {
            var label = map.Session.History.Undo[^1].Label;
            Report(map.Run(() => map.Editor.Undo(map.Session)), $"Undid {Words(label)}");
        }
    }

    public void Redo()
    {
        if (CanRedo)
        {
            var label = map.Session.History.Redo[^1].Label;
            Report(map.Run(() => map.Editor.Redo(map.Session)), $"Did {Words(label)} again");
        }
    }

    public void Delete()
    {
        if (HasSelection && Do("delete") is { } result)
        {
            map.Session.Selection = LevelSelection.Empty;
            map.Say(result.Deleted.Count == 1 ? $"Deleted {result.Deleted[0].Name}" : $"Deleted {result.Deleted.Count} objects");
        }
    }

    /// <summary>Copies the selection one grid step to the side, where the copy can be seen and grabbed.</summary>
    public void Duplicate()
    {
        var step = map.Session.Grid.Size;
        var offset = map.View.IsFlat ? (map.View.Right - map.View.Up) * step : new Vector3(step, 0, step);
        if (HasSelection && Do("duplicate", new { offset }) is { } result)
        {
            map.Session.Selection = SelectTool.Outermost(map, result);
        }
    }

    public void Group()
    {
        if (HasSelection && Do("group") is { } result)
        {
            map.Session.Selection = LevelSelection.Of(result.Created.Where(info => info.Kind == LevelObjectKind.Group).Select(info => info.Id));
        }
    }

    public void Ungroup()
    {
        var groups = map.Session.Selection.Objects.Where(id => map.Scene.Find(id) is { Kind: LevelObjectKind.Group }).ToList();
        if (groups.Count == 0)
        {
            return;
        }

        var members = map.Scene.Objects.Where(item => groups.Contains(item.Group)).Select(item => item.Id).ToList();
        if (map.ExecuteJson(Json("ungroup", "groups", groups)) != null)
        {
            map.Session.Selection = LevelSelection.Of(map.Session.Selection.Objects.Except(groups).Concat(members));
        }
    }

    /// <summary>Hides objects, or shows them again.</summary>
    public void SetHidden(IEnumerable<StableId> ids, bool hidden)
    {
        var objects = ids.ToList();
        if (objects.Count > 0)
        {
            map.ExecuteJson(LevelJson.Serialize(new { op = "arrange", objects = Names(objects), hidden }));
        }
    }

    public void HideSelection()
    {
        SetHidden(map.Session.Selection.Objects.Where(id => map.Scene.Find(id) != null), true);
        map.Session.Selection = LevelSelection.Empty;
    }

    public void ShowAll()
    {
        SetHidden(map.Scene.Objects.Where(item => item.IsMarkedHidden).Select(item => item.Id), false);
    }

    /// <summary>Moves the selection by one grid step along an axis.</summary>
    public void Nudge(Vector3 direction)
    {
        if (HasSelection)
        {
            map.Execute(new TranslateRequest { Objects = Selection, By = direction * map.Session.Grid.Size });
        }
    }

    /// <summary>Puts a point entity in the middle of the active view.</summary>
    public void AddEntity(string className)
    {
        var target = map.View.Camera.Target;
        var position = map.Session.Grid.SnapPoint(map.View.Kind is LevelView.Top or LevelView.Perspective
            ? new Vector3(target.X, 0, target.Z)
            : target);
        if (map.ExecuteJson(LevelJson.Serialize(new Dictionary<string, object>
                { ["op"] = "create_entity", ["class"] = className, ["position"] = position })) is { } result)
        {
            map.Session.Selection = SelectTool.Outermost(map, result);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The person's own side: selection, grid, views
    // ---------------------------------------------------------------------------------------------------------

    public void SelectAll()
    {
        map.Session.Selection = LevelSelection.Of(map.Scene.Objects.Where(item => item is { HasGeometry: true, IsHidden: false })
            .Select(item => item.Root).Distinct());
    }

    public void SetGrid(float size)
    {
        map.Session.Grid = map.Session.Grid with { Size = Math.Clamp(size, SmallestGrid, LargestGrid) };
        map.Say($"Grid {Snapping.Metres(map.Session.Grid.Size)}");
    }

    public void ToggleSnap()
    {
        var grid = map.Session.Grid;
        map.Session.Grid = grid with { Snap = !grid.Snap };
        map.Say(grid.Snap ? "Snapping is off" : "Snapping is on");
    }

    /// <summary>Shows the selection, or the whole level, in every view.</summary>
    public void Frame()
    {
        if ((map.SelectionBounds ?? map.Scene.VisibleBounds()) is not { } bounds)
        {
            return;
        }

        foreach (var kind in Enum.GetValues<LevelView>())
        {
            // A view that is not shown has no size yet; when it is shown it fits closely enough.
            var view = map.ViewOf(kind) ?? MapView.Of(map.Session, kind, new Vector2(800, 600));
            map.Session.Cameras[MapView.NameOf(kind)] = view.Framing(bounds);
        }
    }

    public void ToggleMaximised(LevelView view)
    {
        map.State.Maximised = map.State.Maximised == null ? view : null;
    }

    /// <summary>Reacts to the keyboard. Called when neither a camera nor a tool used the key.</summary>
    public void Shortcuts(InputFrame input)
    {
        if (!input.KeyboardAvailable)
        {
            return;
        }

        if (Command(Key.Z))
        {
            Undo();
        }
        else if (Command(Key.Z, true) || Command(Key.Y))
        {
            Redo();
        }
        else if (Command(Key.D))
        {
            Duplicate();
        }
        else if (Command(Key.A))
        {
            SelectAll();
        }
        else if (Command(Key.G))
        {
            Group();
        }
        else if (Command(Key.G, true))
        {
            Ungroup();
        }
        else if (input.IsShortcutJustPressed(Key.Delete) || input.IsShortcutJustPressed(Key.Backspace))
        {
            Delete();
        }
        else if (input.IsShortcutJustPressed(Key.H))
        {
            HideSelection();
        }
        else if (input.IsShortcutJustPressed(Key.H, Key.LeftShift) || input.IsShortcutJustPressed(Key.H, Key.RightShift))
        {
            ShowAll();
        }
        else if (input.IsShortcutJustPressed(Key.F))
        {
            Frame();
        }
        else if (input.IsShortcutJustPressed(Key.Space))
        {
            ToggleMaximised(map.State.ActiveView);
        }
        else if (input.IsShortcutJustPressed(Key.LeftBracket))
        {
            SetGrid(map.Session.Grid.Size / 2);
        }
        else if (input.IsShortcutJustPressed(Key.RightBracket))
        {
            SetGrid(map.Session.Grid.Size * 2);
        }
        else if (input.IsShortcutJustPressed(Key.G))
        {
            ToggleSnap();
        }
        else if (input.IsShortcutJustPressed(Key.W))
        {
            map.State.Gizmo = MapGizmo.Move;
        }
        else if (input.IsShortcutJustPressed(Key.E))
        {
            map.State.Gizmo = MapGizmo.Rotate;
        }
        else if (input.IsShortcutJustPressed(Key.R))
        {
            map.State.Gizmo = MapGizmo.Resize;
        }
        else if (input.IsShortcutJustPressed(Key.Escape))
        {
            map.Session.Selection = LevelSelection.Empty;
        }
        else if (input.IsShortcutJustPressed(Key.Tab))
        {
            // The key for working on the faces and corners of one solid. A tool with this shortcut will take it over.
            if (Choose(Key.Tab) == false)
            {
                map.Say("Editing single faces is not built yet.");
            }
        }
        else if (map.Tools.FirstOrDefault(tool => input.IsShortcutJustPressed(tool.Shortcut)) is { } chosen)
        {
            map.State.Tool = chosen.Id;
        }
        else
        {
            foreach (var (key, direction) in Arrows())
            {
                if (input.IsShortcutJustPressed(key))
                {
                    Nudge(direction);
                }
            }
        }

        return;

        // Ctrl everywhere, and Cmd as well, which is what a Mac user presses.
        bool Command(Key key, bool shift = false)
        {
            return ((Key[])[Key.LeftControl, Key.RightControl, Key.LeftSuper, Key.RightSuper]).Any(modifier => shift
                ? input.IsShortcutJustPressed(key, modifier, Key.LeftShift) || input.IsShortcutJustPressed(key, modifier, Key.RightShift)
                : input.IsShortcutJustPressed(key, modifier));
        }
    }

    private bool Choose(Key key)
    {
        if (map.Tools.FirstOrDefault(tool => tool.Shortcut == key) is not { } tool)
        {
            return false;
        }

        map.State.Tool = tool.Id;
        return true;
    }

    // Arrow keys move the way they point on the screen. In the 3D view that is the nearest direction along the ground.
    private IEnumerable<(Key Key, Vector3 Direction)> Arrows()
    {
        var view = map.View;
        var (right, up, back) = (view.Right, view.Up, -view.Forward);
        if (!view.IsFlat)
        {
            right = Math.Abs(right.X) > Math.Abs(right.Z) ? new Vector3(MathF.Sign(right.X), 0, 0) : new Vector3(0, 0, MathF.Sign(right.Z));
            back = new Vector3(0, 1, 0);
            up = Vector3.Cross(back, right);
        }

        yield return (Key.Right, right);
        yield return (Key.Left, -right);
        yield return (Key.Up, up);
        yield return (Key.Down, -up);
        yield return (Key.PageUp, back);
        yield return (Key.PageDown, -back);
    }

    /// <summary>Runs an operation on the selection, with more parameters if it needs them.</summary>
    private EditResult? Do(string operation, object? parameters = null)
    {
        var request = new Dictionary<string, object> { ["op"] = operation, ["objects"] = Selection };
        foreach (var property in parameters?.GetType().GetProperties() ?? [])
        {
            request[property.Name] = property.GetValue(parameters)!;
        }

        return map.ExecuteJson(LevelJson.Serialize(request));
    }

    private static string Json(string operation, string parameter, IEnumerable<StableId> ids)
    {
        return LevelJson.Serialize(new Dictionary<string, object> { ["op"] = operation, [parameter] = Names(ids) });
    }

    // Ids, not names: two users can give the same name at the same moment.
    private static List<string> Names(IEnumerable<StableId> ids)
    {
        return ids.Select(id => id.ToString()).ToList();
    }

    private void Report(EditResult? result, string message)
    {
        if (result != null)
        {
            map.Say(result.Warnings.Count > 0 ? $"{message}. {result.Warnings[0]}" : message);
        }
    }

    /// <summary><c>create_box</c> becomes "create box".</summary>
    public static string Words(string label)
    {
        return label.Replace('_', ' ').ToLower(CultureInfo.InvariantCulture);
    }
}
