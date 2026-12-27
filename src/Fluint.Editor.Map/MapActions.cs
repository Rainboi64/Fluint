//
// MapActions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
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

    /// <summary>The sizes of the grid to choose from, the smallest first.</summary>
    public static IReadOnlyList<float> GridSizes
    {
        get
        {
            List<float> sizes = [];
            for (var size = SmallestGrid; size <= LargestGrid; size *= 2)
            {
                sizes.Add(size);
            }

            return sizes;
        }
    }

    private static readonly string[] Selection = ["@selection"];

    /// <summary>Whether whole objects are selected. In Edit mode none are, even though one is being edited.</summary>
    public bool HasSelection => !map.Edit.IsOn && map.Session.Selection.Objects.Any(id => map.Scene.Find(id) != null);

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

    /// <summary>Removes the selected objects, or in Edit mode the picked faces.</summary>
    public void Delete()
    {
        if (map.Edit is { IsOn: true, Kind: ElementKind.Faces })
        {
            DeleteFaces();
            return;
        }

        if (!map.Edit.Refuses() && HasSelection && Do("delete") is { } result)
        {
            map.Session.Selection = LevelSelection.Empty;
            map.Say(result.Deleted.Count == 1 ? $"Deleted {result.Deleted[0].Name}" : $"Deleted {result.Deleted.Count} objects");
        }
    }

    /// <summary>What the operation is called that removes faces.</summary>
    internal const string DeletesFaces = "delete_faces";
    private const string DeletesGuides = "delete_guides";

    // The block is open there from then on. That is said, because from outside a missing face can look like a dark one.
    private void DeleteFaces()
    {
        var faces = map.Session.Selection.Faces;
        if (map.CanWork() && map.Edit.CanUse(DeletesFaces)
                          && map.ExecuteJson(LevelJson.Serialize(new { op = DeletesFaces, @object = map.Session.Selection.Objects[0].ToString(), faces })) != null)
        {
            map.Say(map.Texts.Text("edit.deleted_faces", "Deleted {0}. The block is open there.", map.Texts.Count(ElementKind.Faces, faces.Length)));
        }
    }

    /// <summary>Gives the selected objects, or in Edit mode the picked faces, another material. An empty one is none.</summary>
    public void SetMaterial(string material)
    {
        OnFaces("set_material", request => request["material"] = material.Trim());
    }

    /// <summary>Makes the image just as large as each picked face, or each face of the selected blocks.</summary>
    public void FitImage()
    {
        OnFaces(FitsImages);
    }

    internal const string FitsImages = "fit_image";

    // An operation on whole objects that also takes some faces of one.
    private void OnFaces(string operation, Action<Dictionary<string, object>>? more = null)
    {
        var request = new Dictionary<string, object> { ["op"] = operation, ["objects"] = Selection };
        if (map.Edit.IsOn)
        {
            request["faces"] = map.Session.Selection.Faces;
        }

        more?.Invoke(request);
        map.ExecuteJson(LevelJson.Serialize(request));
    }

    /// <summary>Takes the tool that draws a shape.</summary>
    /// <param name="shape">The operation that makes it, such as <c>create_room</c>.</param>
    public void Draw(string shape)
    {
        map.State.Shape = shape;
        map.State.Tool = BlockTool.ToolId;
    }

    /// <summary>Takes the tool that cuts holes, which is the one that draws blocks, and says how it does that.</summary>
    public void Cut()
    {
        Draw("create_box");
        map.Say(map.Texts.Text("cut.how", "Draw on the block, then move or scroll down into it. A click cuts."));
    }

    /// <summary>Whether at least two blocks are selected.</summary>
    public bool CanCombine => HasSelection && CombineTool.HasSeveral(map);

    /// <summary>Takes the tool that makes one shape of several blocks. It shows the result before it is taken.</summary>
    public void Combine(SolidCombining? how = null)
    {
        if (!map.CanWork() || map.Edit.Refuses())
        {
            return;
        }

        if (how is { } chosen)
        {
            CombineTool.SetHow(map, chosen);
        }

        map.State.Tool = CombineTool.ToolId;
    }

    public string TitleOf(SolidCombining how)
    {
        return how switch
        {
            SolidCombining.Join => map.Texts.Text("menu.join", "Join"),
            SolidCombining.Overlap => map.Texts.Text("menu.overlap", "Overlap"),
            _ => map.Texts.Text("menu.subtract", "Subtract")
        };
    }

    public string WhatIs(SolidCombining how)
    {
        return how switch
        {
            SolidCombining.Join => map.Texts.Text("join.hint", "One block of all. The walls inside are gone."),
            SolidCombining.Overlap => map.Texts.Text("overlap.hint", "Only what all of them share."),
            _ => map.Texts.Text("subtract.hint", "Takes the others away from the block that was selected first. Scrolling chooses another one.")
        };
    }

    /// <summary>Puts the selection on the clipboard, as the lines that a level file has for it. So it can go into another level, another window or a message.</summary>
    public void Copy()
    {
        if (map.Edit.Refuses() || !HasSelection)
        {
            return;
        }

        var part = map.Document.Copy();
        var kept = map.Session.Selection.Objects.Where(id => part.Registry.TryGetEntity(id, out _))
            .SelectMany(id => part.Registry.TryGetEntity(id, out var entity) ? part.AllMembersOf(entity).Prepend(entity) : []).ToHashSet();
        foreach (var entity in part.Everything().Where(entity => !kept.Contains(entity)))
        {
            part.Registry.Destroy(entity);
        }

        map.WriteClipboard?.Invoke(Encoding.UTF8.GetString(map.Documents.ToBytes(part)));
        _pasted = default;
        map.Say(map.Texts.Text("clipboard.copied", "Copied {0}", NameOfSelection()));
    }

    public void CutOut()
    {
        if (map.Edit.Refuses() || !HasSelection)
        {
            return;
        }

        Copy();
        Delete();
    }

    /// <summary>Brings in what <see cref="Copy" /> has put on the clipboard. Beside the original, or in the same place when that is not in this level.</summary>
    public void Paste()
    {
        if (map.Edit.Refuses() || map.ReadClipboard?.Invoke() is not { Length: > 0 } content)
        {
            return;
        }

        if (!content.StartsWith("{\"fluint_", StringComparison.Ordinal))
        {
            map.Say(map.Texts.Text("clipboard.other", "There are no objects on the clipboard."), true);
            return;
        }

        if (content != _pasted.Content || map.Document != _pasted.Level)
        {
            var isFromHere = map.Document.Everything().Any(entity => content.Contains($"\"id\":\"{map.Document.IdOf(entity)}\"", StringComparison.Ordinal));
            _pasted = (content, map.Document);
            _pastes = isFromHere ? 0 : -1;
        }

        if (map.ExecuteJson(LevelJson.Serialize(new { op = "paste", content, offset = OneStep * (_pastes + 1) })) is { } result)
        {
            _pastes++;
            map.Session.Selection = SelectTool.Outermost(map, result);
        }
    }

    // How often the same was pasted: each one is a step further.
    private int _pastes;
    private (string? Content, LevelDocument? Level) _pasted;

    // To the side, where the copy can be seen and grabbed.
    private Vector3 OneStep => map.View.IsFlat ? (map.View.Right - map.View.Up) * map.Session.Grid.Size : new Vector3(map.Session.Grid.Size, 0, map.Session.Grid.Size);

    private string NameOfSelection()
    {
        var chosen = map.Session.Selection.Objects;
        return chosen.Count() == 1 && map.Scene.Find(chosen.First()) is { } one ? one.Name : map.Texts.Text("line.selected", "{0} objects", chosen.Count());
    }

    /// <summary>Copies the selection one grid step to the side, where the copy can be seen and grabbed.</summary>
    public void Duplicate()
    {
        var offset = OneStep;
        if (!map.Edit.Refuses() && HasSelection && Do("duplicate", new { offset }) is { } result)
        {
            map.Session.Selection = SelectTool.Outermost(map, result);
        }
    }

    public void Group()
    {
        if (!map.Edit.Refuses() && HasSelection && Do("group") is { } result)
        {
            map.Session.Selection = LevelSelection.Of(result.Created.Where(info => info.Kind == LevelObjectKind.Group).Select(info => info.Id));
        }
    }

    public void Ungroup()
    {
        if (map.Edit.Refuses())
        {
            return;
        }

        var groups = map.Session.Selection.Objects.Where(id => map.Scene.Find(id) is { Kind: LevelObjectKind.Group or LevelObjectKind.Repeat }).ToList();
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

    /// <summary>The copies of prefabs among the selection.</summary>
    private IEnumerable<SceneObject> SelectedCopies =>
        map.Session.Selection.Objects.Select(map.Scene.Find).OfType<SceneObject>().Where(item => item.Kind == LevelObjectKind.Copy);

    /// <summary>The prefab that everything selected is a copy of, or null.</summary>
    public string? SelectedPrefab
    {
        get
        {
            var paths = map.Session.Selection.Objects.Select(PrefabOf).Distinct().Take(2).ToList();
            return paths.Count == 1 ? paths[0] : null;
        }
    }

    /// <summary>Whether there is a copy in the selection, also inside of a group.</summary>
    public bool CanDetach
    {
        get
        {
            if (SelectedCopies.Any())
            {
                return true;
            }

            var ids = map.Session.Selection.Objects.ToHashSet();
            return ids.Count > 0 && map.Scene.Objects.Any(item => item.Kind == LevelObjectKind.Copy && map.Scene.IsIn(item, ids));
        }
    }

    /// <summary>The path of the prefab that an object is a copy of, or null.</summary>
    public string? PrefabOf(StableId id)
    {
        return map.Scene.Find(id) is { Kind: LevelObjectKind.Copy } item && map.Document.Registry.TryGet<PrefabLink>(item.Entity, out var link) ? link.Path : null;
    }

    /// <summary>A name for a prefab of the selection: that of the group or object, or what the names have in common.</summary>
    public string PrefabName()
    {
        var names = map.Session.Selection.Objects.Select(map.Scene.Find).OfType<SceneObject>().Select(item => item.Name).ToList();
        var name = names.Count == 0 ? "" : names[0];
        foreach (var other in names.Skip(1))
        {
            var same = name.Zip(other).TakeWhile(pair => pair.First == pair.Second).Count();
            // Only whole words: "table" and "tap" have nothing in common.
            var end = same == name.Length && (same == other.Length || !char.IsLetterOrDigit(other[same])) ? same : name[..same].LastIndexOfAny(['.', '-', '_', ' ']);
            name = end > 0 ? name[..end] : "";
        }

        // "crate-3" is the third crate, but its prefab is any crate.
        name = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') is { Length: > 1 } start && start[^1] == '-' ? start : name;
        name = string.Concat(name.Select(letter => char.IsLetterOrDigit(letter) || letter is '_' or ' ' ? letter : '-')).Trim('-', ' ');
        return name.Length > 0 ? name : "prefab";
    }

    /// <summary>Makes a prefab of the selection and puts its first copy there, which is then selected.</summary>
    /// <returns>Null when it worked, or else why it did not.</returns>
    public LevelError? MakePrefab(string name)
    {
        LevelError? problem = null;
        var result = map.Run(() =>
        {
            var tried = map.Editor.ExecuteJson(map.Session, LevelJson.Serialize(new { op = "make_prefab", objects = Selection, prefab = name.Trim() }));
            problem = tried.Error;
            return tried;
        });
        if (result != null)
        {
            map.Session.Selection = SelectTool.Outermost(map, result);
            Report(result, $"Made {LevelFiles.PrefabPathFor(name)}. What was selected is its first copy now.");
        }
        else if (problem != null)
        {
            // The dialog that asked for the name gives the reason, in its own words.
            map.Say("");
        }

        return problem;
    }

    /// <summary>Opens the prefab of the selected copies, to change all copies of it.</summary>
    public void OpenPrefab()
    {
        if (SelectedPrefab is { } path)
        {
            map.OpenFile?.Invoke(path);
        }
    }

    public void DetachCopy()
    {
        if (CanDetach && Do("detach_copy") is { } result)
        {
            Report(result, "Detached. These are normal objects now, and no longer change with the prefab.");
        }
    }

    /// <summary>Whether something in the selection is repeated, or has grown and is ready, so that it can become normal objects.</summary>
    public bool CanMakePlain
    {
        get
        {
            var ids = map.Session.Selection.Objects.ToHashSet();
            var things = ids.Count == 0 ? [] : map.Scene.Objects.Where(item => item.Kind is LevelObjectKind.Living or LevelObjectKind.Repeat && map.Scene.IsIn(item, ids)).ToList();
            return things.Count > 0 && things.TrueForAll(item => item.Kind == LevelObjectKind.Repeat || map.Document.Growths.Of(item.Id) is { Progress: 1, Problem: null });
        }
    }

    /// <summary>What has grown or is repeated becomes normal objects.</summary>
    public void MakePlain()
    {
        if (CanMakePlain && Do("make_plain") is { } result)
        {
            Report(result, "These are normal objects now, each by itself.");
        }
    }

    /// <summary>The repeat that is selected alone, or null.</summary>
    public SceneObject? SelectedRepeat => !map.Edit.IsOn && map.Session.Selection.Objects is [var only] && map.Scene.Find(only) is { Kind: LevelObjectKind.Repeat } item ? item : null;

    /// <summary>Scrolling and digits say how many the selected repeat has.</summary>
    public void CountRepeat()
    {
        if (SelectedRepeat != null && map.CanWork() && map.Tools.OfType<RepeatTool>().FirstOrDefault() is { } tool)
        {
            if (map.Document.Registry.TryGet<Repeat>(SelectedRepeat.Entity, out var numbers) && numbers.Kind == RepeatKind.Mirror)
            {
                map.Say(map.Texts.Text("repeat.mirror.count", "A mirror always shows two."));
                return;
            }

            tool.CountSelected();
            map.Choose(tool);
        }
    }

    /// <summary>
    ///     A right click means what is under it. Something that is selected already stays selected together with the rest, and in
    ///     Edit mode it is always the block that is edited.
    /// </summary>
    public void SelectForMenu(StableId id)
    {
        if (!map.Edit.IsOn && !id.IsNone && !map.Session.Selection.Objects.Contains(id))
        {
            map.Session.Selection = LevelSelection.Of(id);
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
        if (map.Edit.Refuses())
        {
            return;
        }

        SetHidden(map.Session.Selection.Objects.Where(id => map.Scene.Find(id) != null), true);
        map.Session.Selection = LevelSelection.Empty;
    }

    public void ShowAll()
    {
        SetHidden(map.Scene.Objects.Where(item => item.IsMarkedHidden).Select(item => item.Id), false);
    }

    /// <summary>Moves the selection, or what is picked in Edit mode, by one grid step along an axis.</summary>
    public void Nudge(Vector3 direction)
    {
        if (map.Edit.IsOn ? map.Session.Selection.Picked.Any() : HasSelection)
        {
            SelectionRequests.Run(map, SelectionRequests.Move(map, direction * map.Session.Grid.Size));
        }
    }

    /// <summary>Puts a point entity in the middle of the active view.</summary>
    public void AddEntity(string className)
    {
        var target = map.View.Camera.Target;
        var position = map.Session.Grid.SnapPoint(map.View.Direction is LevelView.Top or LevelView.Bottom or LevelView.Perspective
            ? new Vector3(target.X, 0, target.Z)
            : target);
        var form = map.FormOf(className);
        if (form?.StartsAbove == true && map.Scene.VisibleBounds() is { } level)
        {
            position.Y = MathF.Ceiling(level.Max.Y) + 1;
        }

        if (map.ExecuteJson(LevelJson.Serialize(new Dictionary<string, object>
                { ["op"] = "create_entity", ["class"] = className, ["position"] = position, ["rotation"] = form?.FirstRotation ?? Vector3.Zero })) is { } result)
        {
            map.Session.Selection = SelectTool.Outermost(map, result);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The person's own side: selection, grid, views
    // ---------------------------------------------------------------------------------------------------------

    public void SelectAll()
    {
        if (map.Edit.IsOn)
        {
            map.Edit.PickAll();
            return;
        }

        map.Session.Selection = LevelSelection.Of(map.Inside.Choices(map.Inside.Own([.. map.Scene.Objects
            .Where(item => item is { HasGeometry: true, IsHidden: false }).Select(item => new MapHit(item.Id, default, false))]), false));
    }

    /// <summary>In Edit mode and inside of a group this is the way out, one step at a time, and what is selected stays selected.</summary>
    public void SelectNothing()
    {
        if (map.Edit.IsOn)
        {
            map.Edit.Leave();
        }
        else if (!map.Inside.GoOut())
        {
            map.Session.Selection = LevelSelection.Empty;
        }
    }

    public void SetGrid(float size)
    {
        map.Session.Grid = map.Session.Grid with { Size = Math.Clamp(size, SmallestGrid, LargestGrid) };
        map.Say($"Grid {Snapping.Metres(map.Session.Grid.Size)}");
    }

    /// <summary>Chooses what the arrows around the selection in the 3D view do.</summary>
    public void SetArrows(MapGizmo gizmo)
    {
        map.State.Gizmo = gizmo;
        map.Say(map.Texts.ArrowsOf(gizmo));
    }

    public void ToggleSnap()
    {
        var grid = map.Session.Grid;
        map.Session.Grid = grid with { Snap = !grid.Snap };
        map.Say(grid.Snap ? "Snapping to the grid is off" : "Snapping to the grid is on");
    }

    /// <summary>Whether tools catch corners, edges and the like. See <see cref="IMapContext.Catch" />.</summary>
    public void ToggleCatching()
    {
        map.State.CatchesObjects = !map.State.CatchesObjects;
        map.Say(map.State.CatchesObjects ? map.Texts.Text("catch.on", "Snapping to objects is on") : map.Texts.Text("catch.off", "Snapping to objects is off"));
    }

    /// <summary>Guides are seen and caught, or neither.</summary>
    public void ToggleGuides()
    {
        map.State.ShowsGuides = !map.State.ShowsGuides;
        map.Say(map.State.ShowsGuides ? map.Texts.Text("guides.on", "Guides are shown") : map.Texts.Text("guides.off", "Guides are hidden, and nothing snaps to them"));
    }

    public void ToggleDimensions()
    {
        map.State.ShowsDimensions = !map.State.ShowsDimensions;
        map.Say(map.State.ShowsDimensions ? map.Texts.Text("dimensions.on", "Dimensions are shown") : map.Texts.Text("dimensions.off", "Dimensions are hidden"));
    }

    /// <summary>Whether a loaded module can delete guides.</summary>
    public bool HasGuides => map.Operations.Any(operation => operation.Name == DeletesGuides);

    public void DeleteGuides()
    {
        if (HasGuides)
        {
            map.ExecuteJson($$"""{"op": "{{DeletesGuides}}"}""");
        }
    }

    /// <summary>Shows the selection, or the whole level, in every view.</summary>
    public void Frame()
    {
        if ((map.SelectionBounds ?? map.Edit.Block?.Bounds ?? map.Scene.VisibleBounds()) is not { } bounds)
        {
            return;
        }

        foreach (var (id, info) in map.State.Views)
        {
            // A view that is not shown has no size yet; when it is shown it fits closely enough.
            var view = map.ViewOf(id) ?? MapView.Of(map.Session, id, info.Direction, new Vector2(800, 600));
            map.Session.Cameras[id] = view.Framing(bounds);
        }
    }

    /// <summary>The tool of a group that was used last, at first its first one.</summary>
    public IMapTool LastOf(ToolGroup group)
    {
        var tools = map.Tools.Where(tool => tool.Group?.Id == group.Id).ToList();
        return tools.Find(tool => tool.Id == map.State.LastTools.GetValueOrDefault(group.Id)) ?? tools[0];
    }

    /// <summary>Reacts to the keyboard. Called when neither a camera nor a tool used the key.</summary>
    public void Shortcuts(InputFrame input)
    {
        if (map.Tools.FirstOrDefault(tool => map.Keys.IsPressed(input, MapKeys.ToolAction(tool.Id))) is { } chosen)
        {
            map.Choose(chosen);
            return;
        }

        if (map.Tools.FirstOrDefault(tool => tool.Group is { } group && map.Keys.IsPressed(input, MapKeys.GroupAction(group.Id)))?.Group is { } pressed)
        {
            map.Choose(LastOf(pressed));
            return;
        }

        foreach (var (action, run) in ByName())
        {
            if (map.Keys.IsPressed(input, action))
            {
                run();
                return;
            }
        }

        foreach (var (action, direction) in Arrows())
        {
            if (map.Keys.IsPressed(input, action))
            {
                Nudge(direction);
            }
        }
    }

    private IEnumerable<(string Action, Action Run)> ByName()
    {
        yield return (MapKeys.Walk, map.Walk.Toggle);
        if (map.Walk.IsOn(map.State.ActiveView))
        {
            yield return (MapKeys.Cancel, map.Walk.Leave); // Before it selects nothing. What a tool was doing has been given up by now.
        }

        yield return (MapKeys.Undo, Undo);
        yield return (MapKeys.Redo, Redo);
        yield return (MapKeys.Cut, CutOut);
        yield return (MapKeys.Copy, Copy);
        yield return (MapKeys.Paste, Paste);
        yield return (MapKeys.Duplicate, Duplicate);
        yield return (MapKeys.Delete, Delete);
        yield return (MapKeys.SelectAll, SelectAll);
        yield return (MapKeys.SelectNothing, SelectNothing);
        yield return (MapKeys.Group, Group);
        yield return (MapKeys.Ungroup, Ungroup);
        yield return (MapKeys.OpenPrefab, OpenPrefab);
        yield return (MapKeys.DetachCopy, DetachCopy);
        yield return (MapKeys.MakePlain, MakePlain);
        yield return (MapKeys.Counts, CountRepeat);
        yield return (MapKeys.Join, () => Combine(SolidCombining.Join));
        yield return (MapKeys.Overlap, () => Combine(SolidCombining.Overlap));
        yield return (MapKeys.Subtract, () => Combine(SolidCombining.Subtract));
        yield return (MapKeys.Hide, HideSelection);
        yield return (MapKeys.ShowAll, ShowAll);
        yield return (MapKeys.Frame, Frame);
        yield return (MapKeys.Follow, map.Followed.Toggle);
        yield return (MapKeys.Maximise, () => map.Fill?.Invoke());
        yield return (MapKeys.NextLook, () => map.Looks?.Next(map.State.ActiveView));
        yield return (MapKeys.Section, () => map.Section?.Toggle(map.State.ActiveView));
        yield return (MapKeys.SectionFace, () => map.Section?.AlongFace(map.State.ActiveView));
        yield return (MapKeys.GridSmaller, () => SetGrid(map.Session.Grid.Size / 2));
        yield return (MapKeys.GridLarger, () => SetGrid(map.Session.Grid.Size * 2));
        yield return (MapKeys.Snap, ToggleSnap);
        yield return (MapKeys.SnapObjects, ToggleCatching);
        yield return (MapKeys.Guides, ToggleGuides);
        yield return (MapKeys.DeleteGuides, DeleteGuides);
        yield return (MapKeys.Dimensions, ToggleDimensions);
        yield return (MapKeys.EditMode, map.Edit.Toggle);
        // What is picked in Edit mode always has the same arrows.
        foreach (var gizmo in map.Edit.IsOn ? [] : Enum.GetValues<MapGizmo>())
        {
            yield return (MapKeys.ArrowsAction(gizmo), () => SetArrows(gizmo));
        }

        foreach (var kind in map.Edit.IsOn ? Enum.GetValues<ElementKind>() : [])
        {
            yield return (MapKeys.KindAction(kind), () => map.Edit.Choose(kind));
        }

        // Last, so that a key a person had given to something else keeps doing that.
        foreach (var follow in map.Follows.All.Where(follow => !follow.IsForElements || map.Edit.IsOn))
        {
            yield return (follow.Key, follow.Begin);
        }
    }

    // Arrow keys move the way they point on the screen. In the 3D view that is the nearest direction along the ground.
    internal IEnumerable<(string Action, Vector3 Direction)> Arrows()
    {
        var view = map.View;
        var (right, up, back) = (view.Right, view.Up, -view.Forward);
        if (!view.IsFlat)
        {
            right = Math.Abs(right.X) > Math.Abs(right.Z) ? new Vector3(MathF.Sign(right.X), 0, 0) : new Vector3(0, 0, MathF.Sign(right.Z));
            back = new Vector3(0, 1, 0);
            up = Vector3.Cross(back, right);
        }

        yield return (MapKeys.NudgeRight, right);
        yield return (MapKeys.NudgeLeft, -right);
        yield return (MapKeys.NudgeUp, up);
        yield return (MapKeys.NudgeDown, -up);
        yield return (MapKeys.NudgeCloser, back);
        yield return (MapKeys.NudgeAway, -back);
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
        if (result == null)
        {
            return;
        }

        if (result.Warnings.Count == 0)
        {
            map.Say(message);
            return;
        }

        // What was left alone comes first: it is the surprise.
        var more = result.Warnings.Count - 1;
        map.Say(more > 0 ? $"{result.Warnings[0]} ({more} more like this)" : result.Warnings[0], true);
    }

    /// <summary><c>create_box</c> becomes "create box".</summary>
    public static string Words(string label)
    {
        return label.Replace('_', ' ').ToLower(CultureInfo.InvariantCulture);
    }
}
