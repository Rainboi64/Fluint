//
// LocalUsers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Multiplayer;

/// <summary>What a host and a guest both need to know about the users of their own program.</summary>
internal static class LocalUsers
{
    /// <summary>What the person here, or their agent, is looking at.</summary>
    public static LevelPresence Presence(LevelDocument document, MapState map, bool isAgent)
    {
        // The person at the screen before a console. Of several agents the one that did something last.
        var session = isAgent
            ? document.Sessions.Where(user => user.Kind == LevelUserKind.Agent).MaxBy(user => user.Work.Seen)
            : document.Sessions.FirstOrDefault(user => user.Kind == LevelUserKind.Person)
              ?? document.Sessions.FirstOrDefault(user => user.Kind == LevelUserKind.Console);
        if (session == null)
        {
            return LevelPresence.None;
        }

        // The number of a view means nothing to somebody else, whose views are others. The direction does.
        var hasCamera = session.Cameras.TryGetValue(map.ActiveView, out var camera);
        var direction = camera.View ?? map.DirectionOf(map.ActiveView);
        var selected = session.Selection.Objects;
        return new LevelPresence(selected.Length > LevelPresence.MostSelected ? selected[..LevelPresence.MostSelected] : selected,
            hasCamera ? direction.ToString().ToLowerInvariant() : null, hasCamera ? camera with { View = direction } : default) { Pointer = session.Work.Pointer };
    }

    /// <summary>
    ///     Ends a drag from outside: what is done stays and can be undone, and everything the tool still wants to do is
    ///     refused with the reason.
    /// </summary>
    /// <param name="session">Whose drag.</param>
    /// <param name="drag">Its number. Nothing happens when it is over already.</param>
    /// <param name="done">What of it is in the level, or null.</param>
    /// <param name="reason">What to tell them.</param>
    public static void StopDrag(LevelSession session, long drag, LevelUndoStep? done, string reason)
    {
        if (session.History.Transaction is not { } transaction || transaction.Drag != drag || transaction.Refusal != null)
        {
            return;
        }

        transaction.Refusal = reason;
        transaction.Changes.Clear();
        Remember(session, done);
    }

    public static void Remember(LevelSession session, LevelUndoStep? step)
    {
        if (step == null)
        {
            return;
        }

        session.History.Undo.Add(step);
        if (session.History.Undo.Count > LevelHistory.Capacity)
        {
            session.History.Undo.RemoveAt(0);
        }
    }

    public static LevelUndoStep? StepOf(string label, IEnumerable<Change> changes)
    {
        var net = EntityChanges.Net(changes);
        return net.Length > 0 ? new LevelUndoStep(label, net) : null;
    }

    /// <summary>The drags of users who left without letting go.</summary>
    public static IEnumerable<LevelHold> Orphans(LevelDocument document, LevelSharing sharing)
    {
        return sharing.Holds.Values.Where(hold => hold.Session != null && !document.Sessions.Contains(hold.Session));
    }
}
