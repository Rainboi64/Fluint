//
// KeptNotes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Editor;

/// <summary>What is being taken back, for the sentences about what was not.</summary>
internal enum KeptVerb
{
    Undo,
    Redo,
    TakeBack,
    Change
}

/// <summary>
///     Says in plain words what undo left alone and because of whom: "Did not undo the move of wall: my-agent changed it
///     after you."
/// </summary>
/// <remarks>
///     Nobody has to write down who changed what: every session's history already holds the values its user left behind,
///     so the one that holds the present value belongs to the person to name.
/// </remarks>
internal sealed class KeptNotes(LevelSession session, KeptVerb verb, string label)
{
    private const string Somebody = "somebody else";

    /// <summary>For an object that the step had created. When redoing, that was a deletion which undo had taken back.</summary>
    public string Creation(StableId id, string who, bool isDeleted = false)
    {
        return Sentence($"the {(verb == KeptVerb.Redo ? "deletion" : "creation")} of", id, who, false, isDeleted);
    }

    /// <summary>For an object that the step had changed.</summary>
    public string Change(StableId id, string who, bool isPartly, bool isDeleted = false)
    {
        var what = label switch
        {
            "move" or "translate" => "the move of",
            "rotate" => "the rotation of",
            "resize" => "the resize of",
            "scale" => "the scaling of",
            _ => $"\"{label.Replace('_', ' ')}\" for"
        };
        return Sentence(what, id, who, isPartly, isDeleted);
    }

    /// <summary>Who gave a component the value it has now.</summary>
    public string WhoChanged(StableId id, string type, object? now)
    {
        return Who(change => change.EntityId == id && change.TypeName == type && Equals(change.NewValue, now))
               ?? FromElsewhere(id) ?? Who(change => change.EntityId == id && change.TypeName == type) ?? Somebody;
    }

    public string WhoDeleted(StableId id)
    {
        return Who(change => change.EntityId == id && change.Kind == ChangeKind.EntityDestroyed) ?? FromElsewhere(id) ?? Somebody;
    }

    // Of people in other programs only the name is known here, not the history.
    private string? FromElsewhere(StableId id)
    {
        return session.Document.Sharing?.ChangedBy.GetValueOrDefault(id);
    }

    private string Sentence(string what, StableId id, string who, bool isPartly, bool isDeleted)
    {
        var start = (verb, isPartly) switch
        {
            (KeptVerb.Undo, false) => "Did not undo",
            (KeptVerb.Undo, true) => "Only partly undid",
            (KeptVerb.Redo, false) => "Did not redo",
            (KeptVerb.Redo, true) => "Only partly redid",
            (KeptVerb.TakeBack, false) => "Did not take back",
            (KeptVerb.TakeBack, true) => "Only partly took back",
            _ => "Could not change"
        };
        return $"{start} {what} {NameOf(id)}: {who} {(isDeleted ? "deleted" : "changed")} it after you.";
    }

    private string NameOf(StableId id)
    {
        var document = session.Document;
        if (document.Registry.TryGetEntity(id, out var entity))
        {
            return document.NameOf(entity);
        }

        // It is gone. Whoever deleted it has its last name.
        return document.Sessions.SelectMany(Changes).Where(change => change.EntityId == id)
            .Select(change => change.NewValue ?? change.OldValue).OfType<ObjectName>().Select(name => name.Value)
            .FirstOrDefault() ?? "an object";
    }

    private string? Who(Func<Change, bool> isTheirs)
    {
        var user = session.Document.Sessions.FirstOrDefault(other => other != session && Changes(other).Any(isTheirs))?.User;

        // Agents are called "name (connection number)". The number says nothing to a person.
        return user != null && user.EndsWith(')') && user.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? user[..end] : user;
    }

    // Newest first. The redo list counts too: taking something back is also a change.
    private static IEnumerable<Change> Changes(LevelSession user)
    {
        var history = user.History;
        return Enumerable.Reverse(history.Transaction?.Changes ?? [])
            .Concat(Enumerable.Reverse(history.Redo).Concat(Enumerable.Reverse(history.Undo)).SelectMany(step => step.Changes));
    }
}
