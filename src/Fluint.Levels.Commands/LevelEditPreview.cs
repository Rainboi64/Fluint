//
// LevelEditPreview.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

/// <summary>Shows what a <c>level-edit</c> makes while it is still written: every operation as soon as it is complete.</summary>
/// <remarks>It tries them out on a copy, see <see cref="LevelPreview" />. Whoever draws the level finds them there.</remarks>
public sealed class LevelEditPreview(LevelWorkspace? workspace = null, ILevelEditor? editor = null) : ICommandPreview
{
    // Normally an operation takes longer to write than to try out. When many arrive at once they are spread over several frames.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(4);

    public string Command => LevelEdit.Name;

    public bool Show(CommandDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var operations = draft.Input.ItemsOf(LevelEdit.OperationsName);
        if (workspace?.Current is not { } level || editor == null || operations.Count == 0)
        {
            return false;
        }

        // The person opened another level meanwhile, and that is where the call will go.
        End(draft, session => session.Document != level);
        level.Sharing?.RequireBuild(workspace.SessionFor(level, draft.Caller));

        var session = workspace.SessionFor(level, draft.Caller);
        var next = session.Preview?.Of(draft)?.Operations ?? 0;
        if (next >= operations.Count)
        {
            return false;
        }

        var preview = session.Preview ??= new LevelPreview(session);
        var pointer = preview.Session.Work.Pointer;
        var clock = Stopwatch.StartNew();
        do
        {
            // One that does not work is left out: it may be right in the level itself, and otherwise the call will say what is wrong.
            var steps = preview.Session.History.Undo;
            var result = editor.ExecuteJson(preview.Session, operations[next++].GetRawText());
            preview.Add(draft, result.Ok ? steps.SelectMany(step => step.Changes).Select(change => change.EntityId) : []);
            steps.Clear();
        }
        while (next < operations.Count && clock.Elapsed < Patience);

        // The cursor goes to what was made last, as if it had been put there by hand.
        if (preview.Session.Work.Pointer is { } now && now != pointer)
        {
            session.Work.PointAt(now.Position);
        }

        return next < operations.Count;
    }

    public void End(CommandDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        End(draft, _ => true);
    }

    private void End(CommandDraft draft, Func<LevelSession, bool> where)
    {
        foreach (var session in workspace?.Documents.SelectMany(document => document.Sessions).Where(where).ToList() ?? [])
        {
            // The copy stays while another call is shown on it, which may use what this one made.
            if (session.Preview is { } preview && preview.Remove(draft) && preview.Edits.Count == 0)
            {
                session.Preview = null;
            }
        }
    }
}
