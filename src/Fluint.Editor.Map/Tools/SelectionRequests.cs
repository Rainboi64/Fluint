//
// SelectionRequests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     The operation that moves, turns or scales what is selected: whole objects, or in Edit mode what is picked in a block.
/// </summary>
/// <remarks>
///     In Edit mode turning and scaling are the operations <c>rotate_elements</c> and <c>scale_elements</c>. They have the
///     parameters of <c>rotate</c> and <c>scale</c>, but like <c>move_elements</c> with <c>object</c>, <c>vertices</c>,
///     <c>edges</c> and <c>faces</c>. As soon as a module brings one, its key works, with axes, numbers and snapping.
/// </remarks>
internal static class SelectionRequests
{
    private static readonly string[] Selection = ["@selection"];

    /// <summary>Whether there is an operation for it.</summary>
    public static bool Has(IMapContext context, MapGizmo mode)
    {
        return context.Session.Selection.Editing == null || mode == MapGizmo.Move || context.Operations.Any(operation => operation.Name == NameOf(mode));
    }

    public static object Move(IMapContext context, Vector3 by)
    {
        var selection = context.Session.Selection;
        return selection.Editing == null
            ? new TranslateRequest { Objects = Selection, By = by }
            : new MoveElementsRequest
            {
                Object = selection.Objects[0].ToString(), By = by, Vertices = selection.Vertices, Edges = selection.Edges,
                Faces = selection.Faces.IsEmpty ? null : FaceSelector.Of(selection.Faces.AsSpan())
            };
    }

    public static object Rotate(IMapContext context, LevelAxis axis, float degrees, Vector3 pivot)
    {
        return context.Session.Selection.Editing == null
            ? new RotateRequest { Objects = Selection, Axis = axis, Degrees = degrees, Pivot = pivot }
            : Elements(context, MapGizmo.Rotate, new Dictionary<string, object> { ["axis"] = axis, ["degrees"] = degrees, ["pivot"] = pivot });
    }

    public static object Scale(IMapContext context, Vector3 factor, Vector3 pivot)
    {
        return context.Session.Selection.Editing == null
            ? new ScaleRequest { Objects = Selection, Factor = factor, Pivot = pivot }
            : Elements(context, MapGizmo.Resize, new Dictionary<string, object> { ["factor"] = factor, ["pivot"] = pivot });
    }

    /// <summary>Runs what one of the others gave.</summary>
    public static EditResult? Run(IMapContext context, object request)
    {
        return request is string json ? context.ExecuteJson(json) : context.Execute(request);
    }

    /// <summary>For <see cref="ILevelEditor.Amend" />, which has no typed form.</summary>
    public static string AsJson(object request)
    {
        return request switch
        {
            string json => json,
            MoveElementsRequest move => LevelJson.Serialize(new { op = "move_elements", @object = move.Object, by = move.By, vertices = move.Vertices, edges = move.Edges, faces = move.Faces }),
            _ => LevelJson.Serialize(request)
        };
    }

    private static string NameOf(MapGizmo mode)
    {
        return mode == MapGizmo.Rotate ? "rotate_elements" : "scale_elements";
    }

    private static string Elements(IMapContext context, MapGizmo mode, Dictionary<string, object> request)
    {
        var selection = context.Session.Selection;
        request["op"] = NameOf(mode);
        request["object"] = selection.Objects[0].ToString();
        request[selection.Editing switch { ElementKind.Corners => "vertices", ElementKind.Edges => "edges", _ => "faces" }] = selection.Editing switch
        {
            ElementKind.Corners => selection.Vertices,
            ElementKind.Edges => (object)selection.Edges,
            _ => selection.Faces
        };
        return LevelJson.Serialize(request);
    }
}
