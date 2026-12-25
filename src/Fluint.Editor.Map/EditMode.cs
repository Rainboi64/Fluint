//
// EditMode.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map;

/// <summary>Working on the corners, edges and faces of one block: in and out, what is picked, and how that is shown.</summary>
/// <remarks>
///     It has no state. Everything is in the <see cref="LevelSelection" /> of the person's session, so a command can do the same,
///     each level is as it was left, and the module can be replaced in the middle. What the mouse does is up to the tools with
///     <see cref="IMapTool.IsForElements" />.
/// </remarks>
public sealed class EditMode(MapController map, ILocalizationManager? texts)
{
    private readonly ElementPicker _picker = new();

    // What was checked last, so that nothing is looked through again until something changes.
    private (int Version, LevelSelection? Selection) _checked;

    public bool IsOn => map.Session.Selection.Editing != null;

    /// <summary>What a click picks.</summary>
    public ElementKind Kind => map.Session.Selection.Editing ?? map.State.ElementKind;

    /// <summary>The block that is edited, or null.</summary>
    public SceneObject? Block => map.Session.Selection is { Editing: not null, Objects: [var id] } && map.Scene.Find(id) is { Solid: not null } block ? block : null;

    /// <summary>The box around what is picked, or null.</summary>
    internal LevelBounds? Bounds
    {
        get
        {
            if (Block is not { Solid: { } solid } block)
            {
                return null;
            }

            var corners = PickedCorners();
            return LevelBounds.Around(block.Points.Where((_, i) => corners.Contains(solid.Vertices[i].Id)));
        }
    }

    /// <summary>The corners of everything that is picked, by id.</summary>
    internal HashSet<int> PickedCorners()
    {
        return Block is { Solid: { } solid } ? [.. map.Session.Selection.Existing(solid).Picked.SelectMany(element => element.CornersIn(solid))] : [];
    }

    // ---------------------------------------------------------------------------------------------------------
    // What keys, menus, buttons and panels do
    // ---------------------------------------------------------------------------------------------------------

    public void Toggle()
    {
        if (IsOn)
        {
            Leave();
        }
        else
        {
            Enter();
        }
    }

    public void Enter()
    {
        if (TryEnter(out var problem) is { } inside)
        {
            map.Session.Selection = inside;
        }

        map.Say(problem ?? "", problem != null); // Nothing to say, so that the line at the bottom shows the keys.
    }

    /// <summary>Why Edit mode cannot begin with what is selected, or null when it can.</summary>
    internal string? WhyNotEnter()
    {
        TryEnter(out var problem);
        return problem;
    }

    private LevelSelection? TryEnter(out string? problem)
    {
        problem = map.State.PendingBlock != null ? texts.Text("edit.pending", "Finish the new block first.") : null;
        if (problem != null)
        {
            return null;
        }

        try
        {
            return SolidElements.Enter(map.Document, map.Session.Selection.Objects, map.State.ElementKind);
        }
        catch (LevelEditException reason)
        {
            problem = texts.Text(reason.Code.Replace("edit_", "edit.refused."), reason.Message);
            return null;
        }
    }

    public void Leave()
    {
        map.Session.Selection = LevelSelection.Of(map.Session.Selection.Objects);
    }

    public void Choose(ElementKind kind)
    {
        map.State.ElementKind = kind;
        if (Block is { Solid: { } solid })
        {
            map.Session.Selection = map.Session.Selection.As(kind, solid);
        }
    }

    public void PickAll()
    {
        if (Block is { Solid: { } solid })
        {
            map.Session.Selection = map.Session.Selection.Picking(SolidElements.Of(solid, Kind));
        }
    }

    /// <summary>Says that something only works on whole objects. False outside of Edit mode, where it does.</summary>
    public bool Refuses()
    {
        if (IsOn)
        {
            map.Say(texts.Text("edit.objects_only", "This works on whole objects. {0} leaves Edit mode.", map.Keys.NameOf(MapKeys.EditMode)), true);
        }

        return IsOn;
    }

    /// <summary>Whether an operation can be used on what is picked. If not, it says why. Always true outside of Edit mode.</summary>
    /// <param name="operation">Its name.</param>
    /// <param name="onlyFaces">For one that only works on faces: what to say when something else is picked.</param>
    internal bool CanUse(string operation, string? onlyFaces = null)
    {
        var problem = WhyNot(operation, onlyFaces);
        if (problem != null)
        {
            map.Say(problem, true);
        }

        return problem == null;
    }

    /// <summary>The same without saying it: why an operation cannot be used on what is picked, or null when it can.</summary>
    internal string? WhyNot(string operation, string? onlyFaces = null)
    {
        return !IsOn ? null
            : map.SelectionBounds == null ? texts.Text("edit.nothing_picked", "Nothing is picked. Click a corner, an edge or a face first.")
            : onlyFaces != null && Kind != ElementKind.Faces ? onlyFaces
            : map.Operations.All(known => known.Name != operation) ? texts.Text("edit.no_operation", "This needs the operation {0}, and no loaded module has it.", operation)
            : null;
    }

    /// <summary>Why an operation was refused, for a person with keys and a mouse. Null when its own words are fine for that.</summary>
    internal string? Explain(LevelError error)
    {
        return !IsOn ? null : error.Code switch
        {
            "folds_over" => texts.Text("edit.refused.folds_over",
                "The new sides would lie on faces that are there already. {0} moves the face itself. For a pit, press {1} first, then {2} with the inner face.",
                map.Keys.NameOf(MapKeys.Move), map.Keys.NameOf(MapKeys.Inset), map.Keys.NameOf(MapKeys.Extrude)),
            "no_direction" => texts.Text("edit.refused.no_direction",
                "These faces look to opposite sides, so together they have no way out. Extrude them one after the other."),
            "too_wide" => texts.Text("edit.refused.too_wide", "The rim is too wide for this face. {0}", error.Hint ?? ""),
            _ => null
        };
    }

    // ---------------------------------------------------------------------------------------------------------
    // For the controller
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     Notices what happened to the block: undone, deleted, hidden or changed by somebody else. Edit mode ends when it is
    ///     gone, and what it no longer has is no longer picked.
    /// </summary>
    internal void Check()
    {
        var selection = map.Session.Selection;
        if (selection.Editing == null || (_checked.Version == map.Scene.Version && ReferenceEquals(_checked.Selection, selection)))
        {
            return;
        }

        if (Block is not { IsHidden: false } block)
        {
            Leave();
            map.Say(texts.Text("edit.gone", "The block is no longer there, so Edit mode has ended."), true);
            return;
        }

        map.Session.Selection = selection.Existing(block.Solid!);
        _checked = (map.Scene.Version, map.Session.Selection);
    }

    internal IReadOnlyList<ElementHit> Pick(Vector2 point, ElementKind kind)
    {
        return Block is { } block ? _picker.At(block, map.View, point, kind) : [];
    }

    internal IReadOnlyList<SolidElement> PickInside(Vector2 from, Vector2 to, ElementKind kind, bool whole)
    {
        return Block is { } block ? _picker.Inside(block, map.View, from, to, kind, whole) : [];
    }

    /// <summary>The marks that have a size on the screen and not in the level. Lines and areas are in the picture of the view.</summary>
    internal void Draw(IMapPainter painter)
    {
        if (Block is not { Solid: { } solid } block)
        {
            return;
        }

        var view = painter.View;
        var selection = map.Session.Selection;
        var hovered = map.IsDragging ? [] : map.HoveredElements;
        if (Kind == ElementKind.Corners)
        {
            var picked = selection.Vertices.ToHashSet();
            for (var i = 0; i < block.Points.Length; i++)
            {
                if (view.TryToScreen(block.Points[i], out var at) && _picker.IsCornerVisible(block, view, i))
                {
                    var corner = ElementPicker.CornerOf(block, i);
                    Mark(at, picked.Contains(corner.A), hovered.Contains(corner));
                }
            }
        }
        else if (Kind == ElementKind.Edges && view.IsFlat)
        {
            // An edge seen along its length is no line, but it can be picked all the same.
            var picked = selection.Edges.ToHashSet();
            foreach (var ends in block.Edges)
            {
                var (from, to) = (view.ToScreen(block.Points[ends.From]), view.ToScreen(block.Points[ends.To]));
                if (Vector2.Distance(from, to) < 1)
                {
                    var edge = ElementPicker.EdgeOf(block, ends);
                    Mark(from, picked.Contains(edge.Edge), hovered.Contains(edge));
                }
            }
        }

        painter.Label(new Vector2(painter.Size.X * 0.5f, 20), $"{texts.Text("edit.title", "Edit mode: {0}", block.Name)} · {texts.NameOf(Kind)}", ThemeColor.Accent);
        return;

        void Mark(Vector2 at, bool isPicked, bool isHovered)
        {
            var half = Vector2.One * (isPicked || isHovered ? 4 : 2.5f);
            painter.Fill(at - half - Vector2.One, at + half + Vector2.One, ThemeColor.Backdrop, 0.9f, 1);
            painter.Fill(at - half, at + half, isPicked ? ThemeColor.Accent : isHovered ? ThemeColor.Hovered : ThemeColor.Wire, 1, 1);
        }
    }
}
