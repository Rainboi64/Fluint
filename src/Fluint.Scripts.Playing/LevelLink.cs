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
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

/// <summary>Shows in the level what the runs do, and puts the result of each into it at its end as one undo step.</summary>
/// <remarks>
///     While they play, the changes are edits of a session that belongs to no person. So they are in nobody's undo list, and
///     everybody can go on working and undo their own steps. When a run ends, what is shown of the objects that it changed is taken back, in the same
///     moment its result is made in the session of whoever started it, and what others are doing to the same objects is shown on top of that again.
///     Only <see cref="Collect" /> is called from the thread of the runs.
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
    private readonly LevelDocument _level;
    private readonly LevelWriter _preview;

    // What is shown, for the objects that are not as they are without the runs.
    private readonly Dictionary<int, Pending> _shown = [];

    // How the level is without the runs that go on.
    private readonly Dictionary<int, LevelEntry> _start;
    private Dictionary<int, Pending> _pending = [];
    private string _label = "";
    private LevelSession? _session;
    private IReadOnlyList<LevelSession> _starters = [];

    public LevelLink(LevelDocument level, ILevelEditor editor)
    {
        _level = level;
        _editor = editor;
        _start = LevelWriter.Read(level).ToDictionary(entry => entry.Shown.Number);
        _preview = new LevelWriter(level, _start, true);
    }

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
        return new World([.. _start.OrderBy(pair => pair.Key).Select(pair => pair.Value.Shown)], _level.Objects().Select(_level.NameOf));
    }

    /// <summary>Who has started the runs that go on. A run can do no more than they may, and neither can the picture of it.</summary>
    /// <param name="starters">The sessions.</param>
    /// <param name="label">What others see as the one who makes these changes.</param>
    public void SetStarters(IReadOnlyList<LevelSession> starters, string label)
    {
        _label = label;
        if (_session != null && (starters.Count == 0 || KindOf(starters) != _session.Kind))
        {
            _level.CloseSession(_session);
            _session = null;
        }

        _starters = starters;
    }

    /// <summary>Notes what the last moment has changed.</summary>
    /// <param name="world">The objects.</param>
    /// <param name="nameOf">The name of a run.</param>
    public void Collect(World world, Func<int, string> nameOf)
    {
        if (world.Dirty.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            foreach (var number in world.Dirty)
            {
                _pending[number] = new Pending(world.Objects[number], world.MakerOf(number) is var maker and > 0 ? nameOf(maker) : "");
            }
        }

        world.Dirty.Clear();
    }

    /// <summary>Shows some of what is new, for a few milliseconds.</summary>
    /// <returns>Whether that was all.</returns>
    public bool Show()
    {
        KeyValuePair<int, Pending>[] changes;
        lock (_gate)
        {
            changes = [.. _pending.OrderBy(change => change.Key)];
            _pending = [];
        }

        var clock = Stopwatch.StartNew();
        var done = 0;
        var held = new List<KeyValuePair<int, Pending>>();
        if (!MayBuild())
        {
            done = changes.Length; // Only the picture is missing. Settle tells whoever started the run.
        }

        while (done < changes.Length && (done == 0 || clock.Elapsed < Budget))
        {
            var some = changes.AsSpan(done, Math.Min(Together, changes.Length - done)).ToArray();
            Edit(edit =>
            {
                foreach (var (number, change) in some)
                {
                    if (_preview.Write(edit, number, change.Item, change.Group))
                    {
                        _shown[number] = change;
                    }
                    else
                    {
                        held.Add(KeyValuePair.Create(number, change));
                    }
                }
            });
            done += some.Length;
        }

        lock (_gate)
        {
            // What has changed again in the meantime is newer than what is left here.
            foreach (var (number, change) in changes.Skip(done))
            {
                _pending.TryAdd(number, change);
            }

            var isDone = _pending.Count == 0;
            foreach (var (number, change) in held)
            {
                _pending.TryAdd(number, change); // Again when they let go, but there is no hurry.
            }

            return isDone;
        }
    }

    /// <summary>Takes back what was shown of a run that has ended and, if wanted, makes its result.</summary>
    /// <param name="ending">What it has done.</param>
    /// <param name="isLast">Whether nothing goes on after it, so that nothing is left to be shown.</param>
    public void Settle(Ending ending, bool isLast)
    {
        var starter = ending.Starter;
        _level.Sharing?.RequireBuild(starter);
        var numbers = ending.Outcomes.Select(outcome => outcome.Id).ToHashSet();
        TakeBack(isLast ? null : numbers);
        var result = new LevelWriter(_level, _start, false);
        result.Foreign.UnionWith(_preview.Foreign.Where(numbers.Contains));
        if (ending.IsKept && numbers.Count > 0)
        {
            var steps = starter.History.Undo;
            var before = steps.Count == 0 ? null : steps[^1];
            _editor.Edit(starter, ending.Label, edit =>
            {
                foreach (var (id, wanted, _) in ending.Outcomes)
                {
                    if (!result.Write(edit, id, wanted, ending.Name))
                    {
                        result.Foreign.Add(id);
                    }
                }
            });
            ending.Step = steps.Count > 0 && steps[^1] != before ? steps[^1] : null;
            foreach (var (id, wanted, _) in ending.Outcomes.Where(outcome => !result.Foreign.Contains(outcome.Id)))
            {
                if (_start.TryGetValue(id, out var old))
                {
                    ending.Changed.Add(old.Id);
                }

                if (wanted == null)
                {
                    _start.Remove(id);
                }
                else if (result.EntryOf(id) is { } entry)
                {
                    _start[id] = entry;
                    ending.Changed.Add(entry.Id);
                }
            }
        }

        lock (_gate)
        {
            foreach (var (id, wanted, isShared) in ending.Outcomes)
            {
                if (isShared && _shown.TryGetValue(id, out var shown))
                {
                    _pending.TryAdd(id, shown);
                }
                else if (!isShared && _pending.TryGetValue(id, out var next) && ReferenceEquals(next.Item, wanted))
                {
                    _pending.Remove(id);
                }

                _shown.Remove(id);
            }

            if (isLast)
            {
                _pending.Clear();
                _shown.Clear();
            }
        }

        if (result.Foreign.Count > 0)
        {
            var names = result.Foreign.Order().Take(5).Select(number => _start.GetValueOrDefault(number)?.Shown.Name ?? _preview.EntryOf(number)?.Shown.Name ?? $"{number}");
            ending.Notes.Add($"Somebody else changed {result.Foreign.Count} of the objects while it was playing. They stay as they are: {string.Join(", ", names)}{(result.Foreign.Count > 5 ? ", …" : "")}.");
        }
    }

    /// <summary>Takes over what somebody else has changed in the level. Nothing may be calculated meanwhile.</summary>
    /// <param name="world">The objects.</param>
    /// <param name="keepsEdits">For which objects the changes of the runs still count, on top of what is new.</param>
    public void Sync(World world, IReadOnlySet<int>? keepsEdits = null)
    {
        var known = _start.ToDictionary(pair => pair.Value.Id, pair => pair.Key);
        foreach (var (number, entry) in _preview.Entries)
        {
            known[entry.Id] = number;
        }

        foreach (var entry in LevelWriter.Read(_level))
        {
            if (!known.Remove(entry.Id, out var number))
            {
                TakeOver(world.Objects.Count, entry);
            }
            else if (_preview.IsChangedByOthers(number) || _preview.Foreign.Contains(number))
            {
                TakeOver(number, entry);
            }
        }

        foreach (var number in known.Values.Order())
        {
            TakeOver(number, null);
        }

        void TakeOver(int number, LevelEntry? entry)
        {
            var shown = entry == null ? null : entry.Shown with { Number = number };
            if (entry == null)
            {
                _start.Remove(number);
            }
            else
            {
                _start[number] = entry with { Shown = shown! };
            }

            var keeps = keepsEdits?.Contains(number) == true;
            _preview.Forget(number);
            _shown.Remove(number);
            world.TakeOver(number, shown, keeps);
            lock (_gate)
            {
                _pending.Remove(number);
            }
        }
    }

    /// <summary>Changes objects as if no run was there, and shows afterwards again what the runs have done to them. Nothing may be calculated meanwhile.</summary>
    /// <param name="world">The objects.</param>
    /// <param name="ids">The objects.</param>
    /// <param name="change">Changes them.</param>
    public void Without(World world, IReadOnlySet<StableId> ids, Action change)
    {
        var numbers = _start.Where(pair => ids.Contains(pair.Value.Id)).Select(pair => pair.Key).ToHashSet();
        TakeBack(numbers);
        try
        {
            change();
        }
        finally
        {
            foreach (var number in numbers)
            {
                _shown.Remove(number);
            }

            Sync(world, numbers);
            world.Dirty.UnionWith(numbers);
        }
    }

    private void TakeBack(HashSet<int>? numbers)
    {
        if (_preview.Entries.Any(entry => numbers?.Contains(entry.Key) != false))
        {
            Edit(edit => _preview.Restore(edit, numbers));
        }
    }

    private void Edit(Action<IEditContext> action)
    {
        if (_session is { History.Undo.Count: >= StepsKept })
        {
            _level.CloseSession(_session);
            _session = null;
        }

        // Of the same kind as the starter: in a shared level agents may be allowed less, and a run can do no more than its caller.
        _session ??= _level.OpenSession(_label, KindOf(_starters));
        _editor.Edit(_session, _label, action);
    }

    private static LevelUserKind KindOf(IReadOnlyList<LevelSession> starters)
    {
        return starters.FirstOrDefault(starter => starter.Kind == LevelUserKind.Agent)?.Kind ?? (starters.Count == 0 ? default : starters[0].Kind);
    }

    private bool MayBuild()
    {
        try
        {
            foreach (var starter in _starters)
            {
                _level.Sharing?.RequireBuild(starter);
            }

            return true;
        }
        catch (LevelEditException)
        {
            return false;
        }
    }

    /// <param name="Item">How an object is now, or null when it is gone.</param>
    /// <param name="Group">When a run has made it: the name of that.</param>
    private readonly record struct Pending(WorldObject? Item, string Group);
}

/// <summary>What is to be done in the level now that a run has ended.</summary>
/// <param name="Name">The name of the run, which its group gets.</param>
/// <param name="Label">What the undo step is called.</param>
/// <param name="Starter">Who gets that.</param>
/// <param name="Outcomes">What it has changed.</param>
/// <param name="IsKept">Whether that stays.</param>
/// <param name="Notes">Gets what is to be said about it.</param>
internal sealed record Ending(string Name, string Label, LevelSession Starter, IReadOnlyList<World.Outcome> Outcomes, bool IsKept, List<string> Notes)
{
    /// <summary>The undo step with the result, or null.</summary>
    public LevelUndoStep? Step
    {
        get;
        set;
    }

    /// <summary>The objects that are different because of it.</summary>
    public HashSet<StableId> Changed
    {
        get;
    } = [];
}
