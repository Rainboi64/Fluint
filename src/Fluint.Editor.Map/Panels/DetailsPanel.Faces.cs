//
// DetailsPanel.Faces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

// The faces that are picked in Edit mode: their material, and how its image lies on them.
public sealed partial class DetailsPanel
{
    // An image that is this small cannot be seen, and none has no size at all.
    private const float SmallestImage = 0.001f;

    private void DrawFaces(IPanelUi ui, MapController map, SceneObject block)
    {
        if (block.Solid is not { } solid || map.Session.Selection.Faces is not { IsEmpty: false } picked)
        {
            return;
        }

        var faces = solid.Faces.Where(face => picked.Contains(face.Id)).ToList();
        if (faces.Count == 0)
        {
            return;
        }

        // The fields show the first face. What is typed is for all of them.
        var first = faces[0];
        var key = $"{block.Id}.{first.Id}+{faces.Count - 1}";
        string[] objects = [block.Id.ToString()];
        int[] ids = [.. faces.Select(face => face.Id)];

        ui.Heading(faces.Count == 1 ? Text("faces.one", "Face") : Text("faces.several", "Faces"));
        var used = faces.Select(face => face.Material).Distinct().Take(2).ToList();
        var material = used.Count == 1 ? used[0] : "";
        if (ui.Choice($"face.material.{key}", ref material, Materials(map), Text("details.material", "Material"), true, NoneOr(used.Count)))
        {
            Run(map, new { op = "set_material", objects, faces = ids, material = material.Trim() });
        }

        ui.Heading(Text("faces.image", "Image on the face"));
        if (faces.All(face => face.Material.Length == 0 || map.Images?.Find(face.Material) == null))
        {
            ui.Text(Text("faces.no_image", "The material has no image."), ThemeColor.Muted);
        }

        var shift = ShiftOf(first);
        var hint = Text("faces.shift.hint", "How far the image is moved to the right and up, seen from the front. When it is turned, these turn with it.");
        using (ui.Columns(2))
        {
            var isMoved = ui.Number($"face.shift.x.{key}", ref shift.X, label: Text("faces.shift.x", "Shift x"), hint: hint, step: 0.01f, unit: "m");
            isMoved |= ui.Number($"face.shift.y.{key}", ref shift.Y, label: Text("faces.shift.y", "Shift y"), hint: hint, step: 0.01f, unit: "m");
            if (isMoved)
            {
                Drag(ui, map, ForAll(Begin(ui, faces), face => face.Mapping.Scale,
                    (scale, some) => new { op = "set_uv", objects, faces = some, offset = new Vector2(0 - shift.X / scale.X, 0 - shift.Y / scale.Y) }));
            }
        }

        var size = SizeOf(map, first);
        hint = Text("faces.size.hint", "How large one repeat of the image is. A negative number mirrors it.");
        using (ui.Columns(2))
        {
            var isSized = ui.Number($"face.size.x.{key}", ref size.X, label: Text("faces.size.x", "Width"), hint: hint, step: 0.01f, unit: "m");
            isSized |= ui.Number($"face.size.y.{key}", ref size.Y, label: Text("faces.size.y", "Height"), hint: hint, step: 0.01f, unit: "m");
            if (isSized)
            {
                size = new Vector2(Visible(size.X), Visible(size.Y));
                Drag(ui, map, ForAll(Begin(ui, faces), face => SizeOf(map, face),
                    (before, some) => new { op = "scale_image", objects, faces = some, factor = new Vector2(size.X / before.X, size.Y / before.Y) }));
            }
        }

        var turned = first.Mapping.Rotation;
        if (ui.Number($"face.turn.{key}", ref turned, label: Text("faces.turn", "Turned"), step: 1, unit: "°",
                hint: Text("faces.turn.hint", "Counter-clockwise, around the middle of what is picked.")))
        {
            Drag(ui, map, ForAll(Begin(ui, faces), face => face.Mapping.Rotation,
                (before, some) => new { op = "turn_image", objects, faces = some, degrees = turned - before }));
        }

        var isFixed = first.Mapping.Space == TextureSpace.Object;
        if (ui.Checkbox($"face.fixed.{key}", ref isFixed, Text("faces.fixed", "Moves with the block"),
                Text("faces.fixed.hint", "Otherwise it stays where it is in the world, so that blocks side by side fit together.")))
        {
            Run(map, new { op = "set_uv", objects, faces = ids, space = isFixed ? "object" : "world" });
        }

        var isAlong = first.Mapping.Align == TextureAlign.Face;
        if (ui.Checkbox($"face.along.{key}", ref isAlong, Text("faces.along", "Along the face"),
                Text("faces.along.hint", "On slopes the image is not stretched then. Otherwise it follows the nearest axis of the world.")))
        {
            Run(map, new { op = "set_uv", objects, faces = ids, align = isAlong ? "face" : "axis" });
        }

        using (ui.Columns(2))
        {
            if (ui.Button("face.fit", Text("faces.fit", "Fit"), hint: Text("faces.fit.hint", "Makes the image just as large as each face.")))
            {
                Run(map, new { op = "fit_image", objects, faces = ids });
            }

            if (ui.Button("face.reset", Text("faces.reset", "Reset"), hint: Text("faces.reset.hint", "As on a new block.")))
            {
                Run(map, new { op = "set_uv", objects, faces = ids, space = "world", align = "axis", scale = Vector2.One, offset = Vector2.Zero, rotation = 0 });
            }
        }
    }

    // Faces that were different get the same value, each from what it had. Those that were alike stay fitted together.
    private static List<object> ForAll<T>(IReadOnlyList<SolidFace> faces, Func<SolidFace, T> value, Func<T, int[], object> request)
    {
        return [.. faces.GroupBy(value).Select(alike => request(alike.Key, [.. alike.Select(face => face.Id)]))];
    }

    // The other way round than the stored offset, which says what a point of the face shows.
    private static Vector2 ShiftOf(SolidFace face)
    {
        var mapping = face.Mapping;
        return new Vector2(0 - mapping.Offset.X * mapping.Scale.X, 0 - mapping.Offset.Y * mapping.Scale.Y);
    }

    private static Vector2 SizeOf(MapController map, SolidFace face)
    {
        var surface = map.Materials?.Find(face.Material)?.Surface ?? new MaterialSurface(null);
        return new Vector2(face.Mapping.Scale.X * surface.Width, face.Mapping.Scale.Y * surface.Height);
    }

    private static float Visible(float size)
    {
        return Math.Abs(size) >= SmallestImage ? size : size < 0 ? -SmallestImage : SmallestImage;
    }
}
