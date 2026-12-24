//
// SelectionRequests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     The operation that moves, turns or scales what is selected: whole objects, or in Edit mode what is picked in a block.
/// </summary>
internal static class SelectionRequests
{
    private static readonly string[] Selection = ["@selection"];

    /// <summary>The operation for what is picked in Edit mode.</summary>
    public static string NameOf(MapGizmo mode)
    {
        return mode switch { MapGizmo.Move => "move_elements", MapGizmo.Rotate => "rotate_elements", _ => "scale_elements" };
    }

    public static object Move(IMapContext context, Vector3 by)
    {
        var selection = context.Session.Selection;
        return selection.Editing == null
            ? new TranslateRequest { Objects = Selection, By = by }
            : new MoveElementsRequest { Object = selection.Objects[0].ToString(), By = by }.Picking(selection);
    }

    public static object Rotate(IMapContext context, LevelAxis axis, float degrees, Vector3 pivot)
    {
        var selection = context.Session.Selection;
        return selection.Editing == null
            ? new RotateRequest { Objects = Selection, Axis = axis, Degrees = degrees, Pivot = pivot }
            : new RotateElementsRequest { Object = selection.Objects[0].ToString(), Axis = axis, Degrees = degrees, Pivot = pivot }.Picking(selection);
    }

    public static object Scale(IMapContext context, Vector3 factor, Vector3 pivot)
    {
        var selection = context.Session.Selection;
        return selection.Editing == null
            ? new ScaleRequest { Objects = Selection, Factor = factor, Pivot = pivot }
            : new ScaleElementsRequest { Object = selection.Objects[0].ToString(), Factor = factor, Pivot = pivot }.Picking(selection);
    }

    /// <summary>Runs what one of the others gave, or an operation as JSON.</summary>
    public static EditResult? Run(IMapContext context, object request)
    {
        return request is string json ? context.ExecuteJson(json) : context.Execute(request);
    }

    /// <summary>For <see cref="ILevelEditor.Amend" />, which has no typed form.</summary>
    public static string AsJson(object request)
    {
        return request is MoveElementsRequest move
            ? LevelJson.Serialize(new { op = NameOf(MapGizmo.Move), @object = move.Object, by = move.By, vertices = move.Vertices, edges = move.Edges, faces = move.Faces })
            : LevelJson.Serialize(request);
    }
}
