//
// LevelLink.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;

namespace Fluint.Flows.Engine;

/// <summary>Shows in the level what a run does, and puts the result into it at the end as one undo step.</summary>
/// <remarks>
///     While the flow plays, the changes are edits of a session that belongs to the run. So they are in nobody's undo list, and
///     a person can go on working and undo their own steps. At the end they are taken back, and in the same moment the result is
///     made in the session of whoever started the flow. Only <see cref="Collect" /> is called from the thread of the run.
/// </remarks>
internal sealed class LevelLink
{
    // Of a frame at 60 pictures a second, 16 milliseconds, most belongs to others.
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(4);
    private const int Together = 64;

    // The session remembers its steps, and nobody is ever going to undo them.
    private const int StepsKept = 50;

    private readonly ILevelEditor _editor;
    private readonly Lock _gate = new();
    private readonly string _label;
    private readonly string _name;
    private readonly LevelWriter _preview;
    private readonly List<LevelEntry> _start;
    private readonly HashSet<int> _touched = [];
    private Dictionary<int, FlowObject?> _pending = [];
    private LevelSession? _session;

    public LevelLink(LevelSession starter, ILevelEditor editor, string name, string label)
    {
        Starter = starter;
        Level.Sharing?.RequireBuild(starter); // Said now and not when the flow has ended.
        _editor = editor;
        _name = name;
        _label = label;
        _start = LevelWriter.Read(Level);
        _preview = new LevelWriter(Level, _start, name, true);
    }

    public LevelSession Starter
    {
        get;
    }

    public LevelDocument Level => Starter.Document;

    /// <summary>The undo step with the result, or null.</summary>
    public LevelUndoStep? Step
    {
        get;
        private set;
    }

    /// <summary>What is to be said about the result.</summary>
    public List<string> Notes
    {
        get;
    } = [];

    public bool HasPending
    {
        get
        {
            lock (_gate)
            {
                return _pending.Count > 0;
            }
        }
    }

    public World CreateWorld()
    {
        return new World([.. _start.Select(entry => entry.Shown)], Level.Objects().Select(Level.NameOf));
    }

    /// <summary>Notes what the last tick has changed.</summary>
    public void Collect(World world)
    {
        if (world.Dirty.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            foreach (var number in world.Dirty)
            {
                _pending[number] = world.Objects[number];
                _touched.Add(number);
            }
        }

        world.Dirty.Clear();
    }

    /// <summary>Shows some of what is new, for a few milliseconds.</summary>
    /// <returns>Whether that was all.</returns>
    public bool Show()
    {
        KeyValuePair<int, FlowObject?>[] changes;
        lock (_gate)
        {
            changes = [.. _pending.OrderBy(change => change.Key)];
            _pending = [];
        }

        var clock = Stopwatch.StartNew();
        var done = 0;
        var held = new List<KeyValuePair<int, FlowObject?>>();
        if (!MayBuild())
        {
            done = changes.Length; // Only the picture is missing. Finish tells whoever started the flow.
        }

        while (done < changes.Length && (done == 0 || clock.Elapsed < Budget))
        {
            var some = changes.AsSpan(done, Math.Min(Together, changes.Length - done)).ToArray();
            _editor.Edit(Session(), _label, edit =>
            {
                foreach (var (number, item) in some)
                {
                    if (!_preview.Write(edit, number, item))
                    {
                        held.Add(KeyValuePair.Create(number, item));
                    }
                }
            });
            done += some.Length;
        }

        lock (_gate)
        {
            // What has changed again in the meantime is newer than what is left here.
            foreach (var (number, item) in changes.Skip(done))
            {
                _pending.TryAdd(number, item);
            }

            var isDone = _pending.Count == 0;
            foreach (var (number, item) in held)
            {
                _pending.TryAdd(number, item); // Again when they let go, but there is no hurry.
            }

            return isDone;
        }
    }

    /// <summary>Takes back what was shown and, if wanted, makes the result.</summary>
    public void Finish(World world, bool keep)
    {
        Level.Sharing?.RequireBuild(Starter);
        if (_session != null)
        {
            _editor.Edit(Session(), _label, _preview.Restore);
            Level.CloseSession(_session);
            _session = null;
        }

        var result = new LevelWriter(Level, _start, _name, false);
        result.Foreign.UnionWith(_preview.Foreign);
        var numbers = _touched.Where(number => number < world.AtStart || world.Objects[number] != null).Order().ToList();
        if (keep && numbers.Count > 0)
        {
            var steps = Starter.History.Undo;
            var before = steps.Count == 0 ? null : steps[^1];
            _editor.Edit(Starter, _label, edit =>
            {
                foreach (var number in numbers)
                {
                    if (!result.Write(edit, number, world.Objects[number]))
                    {
                        result.Foreign.Add(number);
                    }
                }
            });
            Step = steps.Count > 0 && steps[^1] != before ? steps[^1] : null;
        }

        if (result.Foreign.Count > 0)
        {
            var names = result.Foreign.Order().Take(5).Select(number => number < _start.Count ? _start[number].Shown.Name : world.Objects[number]?.Name ?? $"{number}");
            Notes.Add($"Somebody else changed {result.Foreign.Count} of the objects while the flow was playing. They stay as they are: {string.Join(", ", names)}{(result.Foreign.Count > 5 ? ", …" : "")}.");
        }
    }

    private bool MayBuild()
    {
        try
        {
            Level.Sharing?.RequireBuild(Starter);
            return true;
        }
        catch (LevelEditException)
        {
            return false;
        }
    }

    private LevelSession Session()
    {
        if (_session is { History.Undo.Count: >= StepsKept })
        {
            Level.CloseSession(_session);
            _session = null;
        }

        // Of the same kind as the starter: in a shared level agents may be allowed less, and a flow can do no more than its caller.
        return _session ??= Level.OpenSession(_label, Starter.Kind);
    }
}
