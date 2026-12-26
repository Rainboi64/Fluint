//
// FollowActions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>Something that begins with one key and then follows the mouse.</summary>
/// <param name="Key">Its name in <see cref="MapKeys" />.</param>
/// <param name="Title">For the menu.</param>
/// <param name="Icon">For the menu.</param>
/// <param name="IsForElements">Whether it only exists in Edit mode.</param>
/// <param name="Begin">Starts it, or says why it cannot.</param>
/// <param name="WhyNot">Why it cannot be done now, or null when it can.</param>
public sealed record FollowAction(string Key, string Title, PanelIcon Icon, bool IsForElements, Action Begin, Func<string?> WhyNot)
{
    /// <summary>What else somebody might call it, for the search.</summary>
    public string? OtherWords
    {
        get;
        init;
    }
}

/// <summary>
///     Move, turn, scale and round, and in Edit mode extrude and inset. The keys, the wheel and the menu all take them from here.
/// </summary>
public sealed class FollowActions(MapController map, ILocalizationManager? texts, ISolidRounder? rounder = null)
{
    /// <summary>Round edges, and how many steps they get.</summary>
    public RoundAction Round
    {
        get;
    } = new(map, rounder, texts);

    public IReadOnlyList<FollowAction> All =>
    [
        new(MapKeys.Move, texts.Text("action.move", "Move"), Icons.Move, false, () => Transform(MapGizmo.Move), () => WhyNot(MapGizmo.Move)) { OtherWords = texts.Text("action.move.words", "shift drag grab") },
        new(MapKeys.Rotate, texts.Text("action.rotate", "Rotate"), Icons.Rotate, false, () => Transform(MapGizmo.Rotate), () => WhyNot(MapGizmo.Rotate)) { OtherWords = texts.Text("action.rotate.words", "turn rotate") },
        new(MapKeys.Scale, texts.Text("action.scale", "Scale"), Icons.Resize, false, () => Transform(MapGizmo.Resize), () => WhyNot(MapGizmo.Resize)) { OtherWords = texts.Text("action.scale.words", "resize scale size stretch") },
        new(MapKeys.Extrude, texts.Text("action.extrude", "Extrude"), Icons.Extrude, true, Extrude, () => map.WhyNotWork() ?? map.Edit.WhyNot(ExtrudeFaces, OnlyFacesExtrude)) { OtherWords = texts.Text("action.extrude.words", "pull out push extrude") },
        new(MapKeys.Inset, texts.Text("action.inset", "Inset"), Icons.Inset, true, Inset, () => map.WhyNotWork() ?? map.Edit.WhyNot(InsetFaces, OnlyFacesInset)) { OtherWords = texts.Text("action.inset.words", "rim border frame") },
        Round.Follow
    ];

    private const string ExtrudeFaces = "extrude_faces", InsetFaces = "inset_faces";

    private string OnlyFacesExtrude => texts.Text("edit.extrude.only_faces",
        "Only faces can be extruded, because a block is closed: a corner or an edge alone would stick out of it. {0} picks faces.", map.Keys.NameOf(MapKeys.Faces));

    private string OnlyFacesInset => texts.Text("edit.inset.only_faces", "Only faces can be inset. {0} picks faces.", map.Keys.NameOf(MapKeys.Faces));

    private string? WhyNot(MapGizmo mode)
    {
        return map.WhyNotWork() ?? map.Edit.WhyNot(SelectionRequests.NameOf(mode)) ?? map.Transform.WhyNot(map, mode);
    }

    private void Transform(MapGizmo mode)
    {
        if (map.CanWork() && map.Edit.CanUse(SelectionRequests.NameOf(mode)))
        {
            map.Transform.Begin(map, mode, map.Pointer);
        }
    }

    private void Extrude()
    {
        if (!map.CanWork() || !map.Edit.CanUse(ExtrudeFaces, OnlyFacesExtrude))
        {
            return;
        }

        var faces = PickedFaces();
        var all = faces.Aggregate(Double3.Zero, (sum, face) => sum + face.Area);

        // Faces that look to opposite sides each go their own way. The mouse then counts for the one it is closest to.
        var closest = faces.MinBy(face => Vector2.Distance(map.View.ToScreen(face.Middle), map.Pointer));
        map.BeginAmount(new MapAmount
        {
            Label = "extrude faces",
            Along = (all.Length > 1e-4 * faces.Sum(face => face.Area.Length) ? all : closest.Area).Normalized().ToVector3(),
            Origin = closest.Middle,
            Request = distance => new ExtrudeFacesRequest { Object = Name, Faces = Selector, Distance = distance }
        }, map.Pointer);
    }

    private void Inset()
    {
        if (map.CanWork() && map.Edit.CanUse(InsetFaces, OnlyFacesInset))
        {
            map.BeginAmount(new MapAmount
            {
                Label = "inset faces",
                Origin = PickedFaces()[0].Middle,
                Request = width => new InsetFacesRequest { Object = Name, Faces = Selector, Distance = width }
            }, map.Pointer);
        }
    }

    private string Name => map.Session.Selection.Objects[0].ToString();

    private FaceSelector Selector => FaceSelector.Of(map.Session.Selection.Faces.AsSpan());

    // In the world. The direction of an area is where the face looks, its length how large it is.
    private List<(Vector3 Middle, Double3 Area)> PickedFaces()
    {
        map.Document.TryGetEdited(map.Session.Selection, out var block, out var solid);
        var pose = map.Document.PoseOf(block);
        return [.. map.Session.Selection.Faces.Select(id => solid.Corners(solid.Face(id)))
            .Select(corners => (pose.ToWorld(PolygonMath.Center(corners)).ToVector3(), pose.DirectionToWorld(PolygonMath.AreaVector(corners))))];
    }
}
