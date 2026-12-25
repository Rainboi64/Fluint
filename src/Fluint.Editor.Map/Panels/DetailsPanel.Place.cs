//
// DetailsPanel.Place.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

// Where the selected things are, how large they are and how they are turned. One thing and a thousand go the same way: a number is
// shown when it is the same for all, and what is typed is done to each of them.
public sealed partial class DetailsPanel
{
    private const float DrawingHeight = 156, NumberWidth = 46;

    // How far the lines with the sizes are from the drawing, in points.
    private const float Away = 11;

    private static readonly string[] Letters = ["X", "Y", "Z"];
    private static readonly ThemeColor[] AxisColors = [ThemeColor.AxisX, ThemeColor.AxisY, ThemeColor.AxisZ];

    private (int Version, LevelSelection? For, SelectedThings Things) _things = (-1, null, new SelectedThings([], []));

    private SelectedThings ThingsOf(MapController map)
    {
        var (version, selection) = (map.Scene.Version, map.Session.Selection);
        if (_things.Version != version || !ReferenceEquals(_things.For, selection))
        {
            _things = (version, selection, SelectedThings.Of(map.Scene, map.Document, selection));
        }

        return _things.Things;
    }

    private void DrawPlace(IPanelUi ui, MapController map, string key, SelectedThings things)
    {
        if (things.Things.Count == 0)
        {
            return;
        }

        if (things.Things is [var single])
        {
            DrawPicture(ui, map, key, things, single);
        }

        var unit = things.Things.Count == 1 ? Text("details.position.hint", "The lowest x, y and z of the box around it.") : Text("details.position.each", "The lowest x, y and z of the box around each.");
        if (Numbers(ui, $"position.{key}", Text("details.place", "Place"), Letters, thing => thing.Bounds.Min, "m", unit, 0.01f) is var (axis, change))
        {
            Change(axis, change, Move);
        }

        if (things.Things.Count > 1 && things.Things.Any(thing => thing.CanStretch)
            && Numbers(ui, $"size.{key}", Text("details.size", "Size"), [Text("details.letter.width", "W"), Text("details.letter.height", "H"), Text("details.letter.depth", "D")],
                thing => thing.Bounds.Size, "m", null, 0.01f) is var (side, larger))
        {
            Change(side, larger, Stretch);
        }

        if (Numbers(ui, $"turn.{key}", Text("details.turned", "Turn"), Letters, thing => thing.Degrees, "°",
                Text("details.turned.hint", "First about x, then y, then z, around its own middle."), 1) is var (about, turn))
        {
            Change(about, turn, Turn);
        }

        return;

        (int Number, NumberChange Change)? Numbers(IPanelUi on, string id, string label, IReadOnlyList<string> letters, Func<SelectedThing, Vector3?> valueOf, string measure, string? hint, float step)
        {
            var isSize = id.StartsWith("size", StringComparison.Ordinal);
            var common = things.Common(valueOf);
            return on.Numbers(id, [.. Enumerable.Range(0, 3).Select(i => new PanelNumber($"{id}.{"xyz"[i]}", letters[i], common[i], $"{label} {letters[i].ToLowerInvariant()}")
            {
                Color = isSize ? ThemeColor.Muted : AxisColors[i], Min = isSize ? Thinnest : null, Step = step, Unit = measure, Hint = hint
            })], label);
        }

        void Change(int number, NumberChange by, Func<SelectedThing, int, NumberChange, IEnumerable<ThingStep>> stepsOf)
        {
            // While something is dragged everything is calculated from where that began.
            var steps = Begin(ui, things).Things.SelectMany(thing => stepsOf(thing, number, by))
                .GroupBy(step => step.Group, (_, alike) => alike.ToList()).Select(alike => alike[0].Request([.. alike.Select(step => step.Id.ToString())])).ToList();
            Apply(ui, map, steps);
        }
    }

    private void Apply(IPanelUi ui, MapController map, List<object> steps)
    {
        if (steps.Count > 0 || ui.IsContinuing)
        {
            // Dragged back to where it began, nothing is left to do, and that has to take the place of what was done.
            Drag(ui, map, steps switch { [] => new { op = "translate", objects = Selection, by = Vector3.Zero }, [var one] => one, _ => steps });
        }
    }

    // What is moved by the same way goes together, so that a thousand things are one step.
    private static IEnumerable<ThingStep> Move(SelectedThing thing, int axis, NumberChange change)
    {
        var by = Vector3.Zero;
        by[axis] = change.Of(thing.Bounds.Min[axis]) - thing.Bounds.Min[axis];
        return by == Vector3.Zero ? [] : [new ThingStep(thing.Id, ("translate", by, default), ids => new { op = "translate", objects = ids, by })];
    }

    private static IEnumerable<ThingStep> Stretch(SelectedThing thing, int axis, NumberChange change)
    {
        var (min, size) = (thing.Bounds.Min, thing.Bounds.Size);
        size[axis] = Math.Max(change.Of(size[axis]), Thinnest);
        return !thing.CanStretch || size == thing.Bounds.Size ? [] : [new ThingStep(thing.Id, ("resize", min, thing.Id), ids => new { op = "resize", objects = ids, min, max = min + size })];
    }

    private static IEnumerable<ThingStep> Turn(SelectedThing thing, int axis, NumberChange change)
    {
        // In a group whose parts are turned in different ways there is no number to go on from, and it is turned by the new one.
        var before = thing.Degrees ?? Vector3.Zero;
        var after = before;
        after[axis] = change.Of(before[axis]);
        // The operation turns about the axes of the world, one after the other. This is what is between the two, as such steps.
        var between = Quaternion.Normalize(Pose.RotationFromDegrees(after) * Quaternion.Conjugate(Pose.RotationFromDegrees(before)));
        var degrees = SelectedThing.DegreesOf(between);
        var pivot = thing.Bounds.Center;
        foreach (var one in Enum.GetValues<LevelAxis>())
        {
            var angle = degrees[(int)one];
            if (Math.Abs(angle) > 1e-3f)
            {
                yield return new ThingStep(thing.Id, ("rotate", new Vector3((int)one, angle, 0), thing.Id), ids => new { op = "rotate", objects = ids, axis = one, degrees = angle, pivot });
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The drawing
    // ---------------------------------------------------------------------------------------------------------

    private void DrawPicture(IPanelUi ui, MapController map, string key, SelectedThings things, SelectedThing thing)
    {
        var (box, size) = (thing.Bounds, thing.Bounds.Size);
        var hasSize = size.Length() > 0;
        // From the front corner: the width goes to the left, the depth to the right, and the height stands at the right end.
        (Vector2 From, Vector2 To, Vector2 Number)[] lines = new (Vector2, Vector2, Vector2)[3];
        ui.Canvas($"drawing.{key}", DrawingHeight, canvas =>
        {
            var place = things.Drawing.Draw(canvas, new Vector2(hasSize ? 34 : 8, hasSize ? 8 : 48), canvas.Size - new Vector2(hasSize ? 58 : 8, hasSize ? 40 : 48));
            if (!hasSize)
            {
                return;
            }

            var (left, front) = (place(new Vector3(box.Min.X, box.Min.Y, box.Max.Z)), place(new Vector3(box.Max.X, box.Min.Y, box.Max.Z)));
            var (right, top) = (place(new Vector3(box.Max.X, box.Min.Y, box.Min.Z)), place(new Vector3(box.Max.X, box.Max.Y, box.Min.Z)));
            var down = Vector2.Normalize(new Vector2(-0.42f, 0.87f));
            lines[0] = Measure(canvas, left, front, down);
            lines[2] = Measure(canvas, front, right, new Vector2(-down.X, down.Y));
            lines[1] = Measure(canvas, right, top, new Vector2(1, 0));
        }, hasSize ? Snapping.Metres(size) : Text("details.no_size", "It has no size."));
        if (!hasSize)
        {
            return;
        }

        string[] names = [Text("details.width", "Width"), Text("details.height", "Height"), Text("details.depth", "Depth")];
        for (var axis = 0; axis < 3; axis++)
        {
            var value = size[axis];
            using (ui.On(lines[axis].Number, NumberWidth))
            using (ui.Disabled(!thing.CanStretch))
            {
                if (!ui.Number($"size.{key}.{"xyz"[axis]}", ref value, Thinnest, label: names[axis], step: 0.01f, unit: "m"))
                {
                    continue;
                }
            }

            var steps = Stretch(Begin(ui, thing), axis, NumberChange.To(value)).Select(step => step.Request([step.Id.ToString()])).ToList();
            Apply(ui, map, steps);
        }
    }

    // A line beside an edge, with two short ones to its ends, as on a drawing on paper.
    private static (Vector2 From, Vector2 To, Vector2 Number) Measure(ICanvas canvas, Vector2 from, Vector2 to, Vector2 outside)
    {
        var (start, end) = (from + outside * Away, to + outside * Away);
        canvas.Line(from + outside * 3, start + outside * 3, ThemeColor.Faint, 1);
        canvas.Line(to + outside * 3, end + outside * 3, ThemeColor.Faint, 1);
        canvas.Line(start, end, ThemeColor.Accent, 1);
        foreach (var tip in (ReadOnlySpan<Vector2>)[start, end])
        {
            canvas.Fill(tip - new Vector2(1.5f, 1.5f), tip + new Vector2(1.5f, 1.5f), ThemeColor.Accent, 1, 1.5f);
        }

        var middle = (start + end) * 0.5f;
        // On the line when that is long enough to go on at both sides of the number, and beside it otherwise.
        var isUpright = Math.Abs(outside.Y) < 0.01f;
        var isLong = !isUpright && (end - start).Length() > NumberWidth + 44;
        return (start, end, isLong ? middle : middle + (isUpright ? new Vector2(NumberWidth / 2, 0) : outside * 15));
    }

    /// <summary>Something to do to one thing. Those with an equal <paramref name="Group" /> are one operation for all of them.</summary>
    private sealed record ThingStep(StableId Id, (string Op, Vector3 By, StableId Alone) Group, Func<string[], object> Request);
}

/// <param name="Id">The object, group or layer that is selected.</param>
/// <param name="Bounds">Around everything in it.</param>
/// <param name="Degrees">How it is turned, or null when the things in it are turned in different ways.</param>
/// <param name="CanStretch">Whether it has a size that can be changed.</param>
internal sealed record SelectedThing(StableId Id, LevelBounds Bounds, Vector3? Degrees, bool CanStretch)
{
    /// <summary>The angles of a rotation, without an error of the last digit, and the short way: 135° about one axis and not 180, 45 and 180.</summary>
    public static Vector3 DegreesOf(Quaternion rotation)
    {
        var one = Pose.RotationToDegrees(rotation);
        var other = new Vector3(Opposite(one.X), one.Y > 0 ? 180 - one.Y : -180 - one.Y, Opposite(one.Z));
        var best = Sum(other) < Sum(one) - 1e-3f ? other : one;
        return new Vector3(Rounded(best.X), Rounded(best.Y), Rounded(best.Z));

        static float Opposite(float angle)
        {
            return angle > 0 ? angle - 180 : angle + 180;
        }

        static float Sum(Vector3 angles)
        {
            return Math.Abs(angles.X) + Math.Abs(angles.Y) + Math.Abs(angles.Z);
        }

        static float Rounded(float angle)
        {
            return MathF.Round(angle, 3);
        }
    }
}

/// <summary>What is selected, as numbers. It never changes: after a change there is another one.</summary>
/// <param name="Things">One for each object, group or layer that is selected.</param>
/// <param name="Objects">Everything in them that can be seen.</param>
internal sealed record SelectedThings(IReadOnlyList<SelectedThing> Things, IReadOnlyList<SceneObject> Objects)
{
    private ObjectDrawing? _drawing;

    /// <summary>What it looks like. For one thing.</summary>
    public ObjectDrawing Drawing => _drawing ??= ObjectDrawing.Of(Objects, Things[0].Bounds);

    /// <summary>The numbers that all things have, and null for one that is not the same everywhere.</summary>
    public double?[] Common(Func<SelectedThing, Vector3?> valueOf)
    {
        var first = valueOf(Things[0]);
        double?[] common = [Clean(first?.X), Clean(first?.Y), Clean(first?.Z)];
        foreach (var thing in Things)
        {
            var value = valueOf(thing);
            for (var axis = 0; axis < 3; axis++)
            {
                // What looks the same in the field is the same: a tenth of a millimetre is rounding.
                if (common[axis] is { } number && (value is not { } has || Math.Abs(has[axis] - number) > 1e-4))
                {
                    common[axis] = null;
                }
            }
        }

        return common;

        // 0.1f is 0.10000000149 as a double.
        static double? Clean(float? number)
        {
            return number is { } value ? Math.Round(value, 5) : null;
        }
    }

    public static SelectedThings Of(MapScene scene, LevelDocument document, LevelSelection selection)
    {
        var ids = selection.Objects.ToHashSet();
        var found = new Dictionary<StableId, (LevelBounds Bounds, Quaternion Turn, bool IsAlike, bool CanStretch)>();
        var objects = new List<SceneObject>();
        foreach (var item in scene.Objects.Concat(scene.Repeats))
        {
            if (!item.HasGeometry || scene.OwnerOf(item, ids) is not { } owner)
            {
                continue;
            }

            if (item.Kind != LevelObjectKind.Repeat)
            {
                objects.Add(item);
            }

            // Something that grows from a point has no size of its own, and an entity has none at all.
            var canStretch = !document.Registry.TryGet<GrownFrom>(item.Entity, out var from) || from.Points.Length >= 2;
            found[owner] = found.TryGetValue(owner, out var known)
                ? (known.Bounds.Union(item.Bounds), known.Turn, known.IsAlike && known.Turn == item.Pose.Rotation, known.CanStretch && canStretch)
                : (item.Bounds, item.Pose.Rotation, true, canStretch);
        }

        return new SelectedThings([.. selection.Objects.Where(found.ContainsKey).Select(id =>
        {
            var (bounds, turn, isAlike, canStretch) = found[id];
            var size = bounds.Size;
            return new SelectedThing(id, bounds, isAlike ? SelectedThing.DegreesOf(turn) : null, canStretch && Math.Min(size.X, Math.Min(size.Y, size.Z)) >= 1e-4f);
        })], objects);
    }
}
