//
// InsideGroup.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map;

/// <summary>Working inside of a group, or of something that has grown: in and out, what a click means there, and the path that shows it.</summary>
/// <remarks>
///     Where the person is inside of is <see cref="LevelSession.Inside" />, so it is theirs alone, each level is as it was left,
///     and the module can be replaced in the middle. The fields here only save work or are about the screen.
/// </remarks>
public sealed class InsideGroup(MapController map, ILocalizationManager? texts)
{
    private const float PathHeight = 22, PathTop = 9;
    private const int LongestName = 24;

    // Where the steps of the path were drawn last, in each view.
    private readonly Dictionary<string, List<(float From, float To, float Top, StableId Group)>> _steps = [];

    // What was checked last, and the groups around the person then: when the innermost is deleted, the next one is left.
    private (LevelSession? Session, int Version, LevelSelection? Selection, StableId Inside) _checked;
    private StableId[] _path = [];

    public bool IsOn => !map.Session.Inside.IsNone;

    /// <summary>What the person is inside of, or null.</summary>
    public SceneObject? Current => IsOn ? map.Scene.Find(map.Session.Inside) : null;

    /// <summary>The same with the groups around it, the outermost first.</summary>
    public IReadOnlyList<SceneObject> Path => PathOf(map.Session.Inside);

    /// <summary>An object with the groups around it, the outermost first.</summary>
    public IReadOnlyList<SceneObject> PathOf(StableId id)
    {
        return [.. Around(id).Reverse().Select(map.Scene.Find).OfType<SceneObject>()];
    }

    // ---------------------------------------------------------------------------------------------------------
    // In and out
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Goes into a group and selects what is under the mouse there.</summary>
    /// <param name="id">What was clicked.</param>
    /// <param name="hits">What is under the mouse.</param>
    /// <returns>False when it is nothing to go into, or when the person is there already.</returns>
    internal bool Enter(StableId id, IReadOnlyList<MapHit> hits)
    {
        if (id == map.Session.Inside || map.Scene.Find(id) is not { Kind: LevelObjectKind.Group or LevelObjectKind.Repeat or LevelObjectKind.Living } group)
        {
            return false;
        }

        var isLiving = group.Kind == LevelObjectKind.Living;
        var hit = hits.FirstOrDefault(hit => Around(hit.Id).Contains(id));
        if (hit.Id.IsNone || (isLiving && hit.Piece == null))
        {
            return false;
        }

        map.Session.Inside = id;
        // One of the others of a repeat is none that can be selected. What it follows can.
        map.Session.Selection = LevelSelection.Of(hit.Id == id && group.Kind == LevelObjectKind.Repeat ? FirstOf(id) : [StepTo(hit.Id, id)]);
        map.Piece = isLiving && hit.Piece is { } piece ? (hit.Id, piece) : null;
        map.Say(""); // So that the line at the bottom shows the way out.
        return true;
    }

    // When there are several, nobody knows which one was meant.
    private IEnumerable<StableId> FirstOf(StableId repeat)
    {
        return map.Scene.Objects.Where(item => item.Group == repeat && item.Kind != LevelObjectKind.Joint).Take(2).Select(item => item.Id).ToList() is [var only] ? [only] : [];
    }

    /// <summary>One step out. What is selected stays selected.</summary>
    /// <returns>False when the person is inside of nothing.</returns>
    public bool GoOut()
    {
        if (!IsOn)
        {
            return false;
        }

        GoTo(Around(map.Session.Inside).ElementAtOrDefault(1));
        return true;
    }

    /// <summary>Back to one of the groups around, or with <see cref="StableId.None" /> to the whole level.</summary>
    public void GoTo(StableId group)
    {
        map.Session.Inside = group;
    }

    /// <summary>
    ///     Notices what happened elsewhere. When the group is gone or hidden, the person is outside of it. And when something
    ///     outside was selected, by a click, in a list or because it is new, they are where that is: what is selected never fades.
    /// </summary>
    internal void Check()
    {
        var (session, selection) = (map.Session, map.Session.Selection);
        if (!IsOn || _checked == (session, map.Scene.Version, selection, session.Inside))
        {
            return;
        }

        if (!IsThere(session.Inside))
        {
            session.Inside = _checked.Session == session ? _path.LastOrDefault(IsThere) : StableId.None;
            map.Say(texts.Text("inside.gone", "The group is no longer there, so you are outside of it."), true);
        }

        foreach (var id in selection.Objects.Where(id => map.Scene.Find(id) != null))
        {
            session.Inside = CommonWith(id);
        }

        _path = [.. Around(session.Inside).Reverse()];
        _checked = (session, map.Scene.Version, selection, session.Inside);

        bool IsThere(StableId id)
        {
            return map.Scene.Find(id) is { Kind: LevelObjectKind.Group or LevelObjectKind.Repeat or LevelObjectKind.Living, IsHidden: false };
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What a click means
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     What a click can select. What is inside comes before everything else, however close that is, because it is faded and
    ///     one works through it.
    /// </summary>
    /// <param name="hits">What is under the mouse.</param>
    /// <param name="parts">The objects themselves, and not the groups they are in.</param>
    internal List<StableId> Choices(IReadOnlyList<MapHit> hits, bool parts)
    {
        var own = Own(hits);
        return [.. (own.Count > 0 ? own : hits).Select(hit => parts ? hit.Id : StepTo(hit.Id, CommonWith(hit.Id))).Distinct()];
    }

    /// <summary>Those that are inside. All of them when the person is inside of nothing.</summary>
    internal IReadOnlyList<MapHit> Own(IReadOnlyList<MapHit> hits)
    {
        return IsOn ? [.. hits.Where(hit => Holds(map.Session.Inside, hit.Id))] : hits;
    }

    /// <summary>An object, the group it is in, the group around that and so on.</summary>
    internal IEnumerable<StableId> Around(StableId id)
    {
        // The limit is for two users who put two groups into each other at the same time.
        for (var depth = 0; depth < 64 && map.Scene.Find(id) is { } item; depth++)
        {
            yield return id;
            id = item.Group;
        }
    }

    // Something that has grown has pieces that are no objects. They are clicked as the thing itself, so that is inside too.
    private bool Holds(StableId group, StableId id)
    {
        return id == group ? map.Scene.Find(id)?.Kind == LevelObjectKind.Living : Around(id).Contains(group);
    }

    // The innermost group around the person that an object is in as well, or none.
    private StableId CommonWith(StableId id)
    {
        return Around(map.Session.Inside).FirstOrDefault(group => Holds(group, id));
    }

    // What is directly in a group and has the object, or is it.
    private StableId StepTo(StableId id, StableId group)
    {
        return id == group ? id : Around(id).TakeWhile(step => step != group).LastOrDefault(id);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The path at the top of every view
    // ---------------------------------------------------------------------------------------------------------

    internal void Draw(IMapPainter painter)
    {
        if (!IsOn)
        {
            _steps.Clear();
            return;
        }

        const string arrow = " > ";
        List<(string Name, StableId Group)> path =
            [(texts.Text("inside.level", "Level"), StableId.None), .. Path.Select(group => (Short(group.Name), group.Id))];
        var isCut = false;
        while (path.Count > 2 && Width() > painter.Size.X - 24)
        {
            path.RemoveAt(1);
            isCut = true;
        }

        var top = map.Edit.IsOn ? PathTop + PathHeight + 4 : PathTop; // Below the title of Edit mode.
        var x = MathF.Round(Math.Max((painter.Size.X - Width()) / 2, 8));
        // Not over the name of the view and its look in the corner.
        top += x - 8 < (map.Section?.EndIn(painter.View.Id) ?? 0) && !map.Edit.IsOn ? PathHeight : 0;
        painter.Fill(new Vector2(x - 8, top), new Vector2(x + Width() + 8, top + PathHeight), ThemeColor.Backdrop, 0.9f, 1);
        var steps = _steps[painter.View.Id] = [];
        for (var i = 0; i < path.Count; i++)
        {
            if (i > 0)
            {
                painter.Text(new Vector2(x, top + 4), Before(i), ThemeColor.Muted);
                x += painter.WidthOf(Before(i));
            }

            var width = painter.WidthOf(path[i].Name);
            var isHot = painter.Pointer is { } at && at.X >= x - 4 && at.X < x + width + 4 && at.Y >= top && at.Y < top + PathHeight;
            painter.Text(new Vector2(x, top + 4), path[i].Name, i == path.Count - 1 ? ThemeColor.Accent : isHot ? ThemeColor.AccentHover : ThemeColor.Text);
            steps.Add((x - 4, x + width + 4, top, path[i].Group));
            x += width;
        }

        return;

        float Width()
        {
            return path.Select((step, i) => painter.WidthOf(step.Name) + (i == 0 ? 0 : painter.WidthOf(Before(i)))).Sum();
        }

        string Before(int i)
        {
            return i == 1 && isCut ? $"{arrow}...{arrow}" : arrow;
        }

        static string Short(string name)
        {
            return name.Length > LongestName ? name[..(LongestName - 3)] + "..." : name;
        }
    }

    /// <summary>The group of the step of the path that is at a point of a view, none for the whole level, or null when no step is there.</summary>
    internal StableId? StepAt(string view, Vector2 point)
    {
        if (!IsOn || !_steps.TryGetValue(view, out var steps))
        {
            return null;
        }

        foreach (var (from, to, top, group) in steps)
        {
            if (point.X >= from && point.X < to && point.Y >= top && point.Y < top + PathHeight)
            {
                return group;
            }
        }

        return null;
    }
}
