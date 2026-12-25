//
// LevelPreview.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>What the edits would make that somebody is still writing, tried out on a copy of the level.</summary>
/// <remarks>
///     <para>
///         It belongs to a <see cref="LevelSession" /> and not to the level: nothing of it is saved, in anybody's undo history or sent to
///         other programs. Whoever draws compares <see cref="Version" /> and asks for <see cref="Changed" />.
///     </para>
///     <para>The copy is the level at the moment the writing began. What others change meanwhile is not in it.</para>
/// </remarks>
public sealed class LevelPreview
{
    private readonly List<LevelDraftedEdit> _edits = [];

    /// <param name="user">Whose edits they are. The copy is tried out with their grid, selection and layer.</param>
    public LevelPreview(LevelSession user)
    {
        ArgumentNullException.ThrowIfNull(user);
        Document = user.Document.Copy();
        Session = Document.OpenSession(user.User, user.Kind);
        (Session.Grid, Session.Selection, Session.ActiveLayer, Session.Inside) = (user.Grid, user.Selection, user.ActiveLayer, user.Inside);
    }

    /// <summary>The copy, with everything that is shown so far.</summary>
    public LevelDocument Document
    {
        get;
    }

    /// <summary>The user in the copy.</summary>
    public LevelSession Session
    {
        get;
    }

    /// <summary>Goes up when <see cref="Changed" /> is something else.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>The edits that are shown, oldest first.</summary>
    public IReadOnlyList<LevelDraftedEdit> Edits => _edits;

    /// <summary>
    ///     The objects that would be new, different or gone. What is new is only in <see cref="Document" />, and what is gone only in the
    ///     level itself.
    /// </summary>
    public IEnumerable<StableId> Changed => _edits.Where(edit => !edit.Draft.IsOver).SelectMany(edit => edit.Changed).Distinct();

    /// <summary>What is shown of a call, or null when that is nothing.</summary>
    public LevelDraftedEdit? Of(CommandDraft draft)
    {
        return _edits.Find(edit => ReferenceEquals(edit.Draft, draft));
    }

    /// <summary>Notes that the next operation of a call was tried out.</summary>
    /// <param name="draft">The call.</param>
    /// <param name="changed">What it changed in <see cref="Document" />. Nothing when it did not work.</param>
    public void Add(CommandDraft draft, IEnumerable<StableId> changed)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(changed);
        var edit = Of(draft);
        if (edit == null)
        {
            _edits.Add(edit = new LevelDraftedEdit(draft));
        }

        edit.Add(changed);
        Version++;
    }

    /// <summary>What a call would do is not shown any more.</summary>
    /// <returns>Whether anything of it was.</returns>
    public bool Remove(CommandDraft draft)
    {
        Version++;
        return _edits.RemoveAll(edit => ReferenceEquals(edit.Draft, draft)) > 0;
    }
}

/// <summary>One call that is being written, as far as it was tried out.</summary>
public sealed class LevelDraftedEdit(CommandDraft draft)
{
    private readonly HashSet<StableId> _changed = [];

    public CommandDraft Draft => draft;

    /// <summary>How many operations were tried out, also those that did not work.</summary>
    public int Operations
    {
        get;
        private set;
    }

    /// <summary>What they changed.</summary>
    public IReadOnlyCollection<StableId> Changed => _changed;

    internal void Add(IEnumerable<StableId> changed)
    {
        Operations++;
        _changed.UnionWith(changed);
    }
}
