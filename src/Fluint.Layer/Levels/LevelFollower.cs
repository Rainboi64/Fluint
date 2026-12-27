//
// LevelFollower.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     Tells a second copy of a level, which another thread works with, what has changed in the first. So the copy is made once, in slices, and afterwards
///     only what has changed is read again, however large the level is.
/// </summary>
/// <remarks>
///     <para>
///         On the thread of the level: <see cref="Read" /> until it says yes, then <see cref="Take" />. On the other thread:
///         <see cref="LevelNews.TellTo" /> with the copy, which begins as <see cref="NewCopy" />.
///     </para>
///     <para>The level does not hold on to it: whoever has no more use for it just forgets it.</para>
/// </remarks>
public sealed class LevelFollower
{
    // The clock is not asked after each one.
    private const int AtOnce = 16;

    private readonly LevelDocument _level;
    private readonly HashSet<StableId> _changed = [];
    private readonly Queue<StableId> _next = [];
    private List<List<LevelNews.Item>> _read = [];
    // Everything from here on was read. From the end to the beginning: what is destroyed meanwhile only moves things to the beginning that were read already.
    private int _rest;
    private readonly bool _hasPrefabs;
    private long _prefabs = -1;

    /// <param name="level">The one that changes.</param>
    /// <param name="withPrefabs">Whether the copy has to know what is in the prefabs. The file of a level does not have that.</param>
    public LevelFollower(LevelDocument level, bool withPrefabs = true)
    {
        ArgumentNullException.ThrowIfNull(level);
        (_level, _hasPrefabs) = (level, withPrefabs);
        _rest = level.Registry.EntityCount;
        _ = new Listener(this, level.Registry);
    }

    /// <summary>Whether there is something that the copy does not know. Costs nothing to ask.</summary>
    public bool HasNews => _rest > 0 || _changed.Count > 0 || _next.Count > 0 || _read.Count > 0 || (_hasPrefabs && _prefabs != _level.Prefabs.Version);

    /// <summary>An empty level for the first news.</summary>
    public LevelDocument NewCopy()
    {
        var copy = new LevelDocument { IsCopy = true, Path = _level.Path };
        if (_level.Path == null)
        {
            copy.IsPrefab = _level.IsPrefab;
        }

        return copy;
    }

    /// <summary>Reads on. Not in the middle of a transaction, or the copy knows what may be taken back.</summary>
    /// <param name="time">About how long it may take.</param>
    /// <returns>Whether all was read, as it is now.</returns>
    public bool Read(TimeSpan time)
    {
        var began = Stopwatch.GetTimestamp();
        var registry = _level.Registry;
        var count = 0;
        while (_rest > 0)
        {
            _rest = Math.Min(_rest, registry.EntityCount) - 1;
            if (_rest >= 0 && registry.GetStableId(registry.Entities[_rest]) is { IsNone: false } id && !_changed.Contains(id))
            {
                Add(id, registry.GetComponents(registry.Entities[_rest]));
            }

            if (++count % AtOnce == 0 && Stopwatch.GetElapsedTime(began) >= time)
            {
                return false;
            }
        }

        _rest = 0;
        while (_next.Count > 0 || _changed.Count > 0)
        {
            if (_next.Count == 0)
            {
                foreach (var one in _changed)
                {
                    _next.Enqueue(one);
                }

                _changed.Clear();
            }

            var id = _next.Dequeue();
            Add(id, registry.TryGetEntity(id, out var entity) ? registry.GetComponents(entity) : null);
            if (++count % AtOnce == 0 && Stopwatch.GetElapsedTime(began) >= time)
            {
                return _next.Count == 0 && _changed.Count == 0;
            }
        }

        return true;
    }

    // In blocks: one list of a large level would have to be moved again and again while it grows, and a picture would wait for that.
    private void Add(StableId id, IReadOnlyList<ComponentRecord>? components)
    {
        if (_read.Count == 0 || _read[^1].Count == LevelNews.Block)
        {
            _read.Add(new List<LevelNews.Item>(_read.Count == 0 ? 4 : LevelNews.Block));
        }

        _read[^1].Add(new LevelNews.Item(id, components));
    }

    /// <summary>What was read since the last time, for the other thread.</summary>
    public LevelNews Take()
    {
        LevelPrefabs? prefabs = null;
        if (_hasPrefabs && _prefabs != _level.Prefabs.Version)
        {
            _prefabs = _level.Prefabs.Version;
            prefabs = new LevelPrefabs();
            prefabs.TakeOver(_level.Prefabs, -1);
            foreach (var content in prefabs.Contents.Values)
            {
                _ = content.Pieces; // Put together when somebody asks for the first time, and that should not be two threads at once.
                _ = content.Problems;
            }
        }

        var news = new LevelNews(_read, prefabs, _level.ContentRevision);
        _read = [];
        return news;
    }

    // Between the two, so that a level that stays open does not keep everybody who has ever followed it.
    private sealed class Listener
    {
        private readonly WeakReference<LevelFollower> _follower;
        private readonly Registry _registry;

        public Listener(LevelFollower follower, Registry registry)
        {
            (_follower, _registry) = (new WeakReference<LevelFollower>(follower), registry);
            registry.ChangeEmitted += Hear;
        }

        private void Hear(in Change change)
        {
            if (_follower.TryGetTarget(out var follower))
            {
                follower._changed.Add(change.EntityId);
            }
            else
            {
                _registry.ChangeEmitted -= Hear;
            }
        }
    }
}

/// <summary>What has changed in a level, see <see cref="LevelFollower" />. Nothing in it changes any more.</summary>
public sealed class LevelNews
{
    internal const int Block = 256;

    // In the order in which they were read. Something that has changed meanwhile is there twice, and the later one counts.
    private readonly List<List<Item>> _objects;
    private readonly LevelPrefabs? _prefabs;

    /// <param name="Id">The object.</param>
    /// <param name="Components">All of it, or null when it is gone.</param>
    internal readonly record struct Item(StableId Id, IReadOnlyList<ComponentRecord>? Components);

    internal LevelNews(List<List<Item>> objects, LevelPrefabs? prefabs, long revision)
    {
        (_objects, _prefabs, Revision) = (objects, prefabs, revision);
    }

    /// <summary>The <see cref="LevelDocument.ContentRevision" /> of the level that this is about.</summary>
    public long Revision
    {
        get;
    }

    /// <summary>What is new, different or gone.</summary>
    public IReadOnlySet<StableId> Changed => field ??= _objects.SelectMany(block => block).Select(item => item.Id).ToHashSet();

    /// <summary>The same with all that is in them, or null for one that is gone, in the order in which it was read. When one is there twice, the later one counts.</summary>
    public IEnumerable<(StableId Id, IReadOnlyList<ComponentRecord>? Components)> Objects => _objects.SelectMany(block => block).Select(item => (item.Id, item.Components));

    /// <summary>Whether what copies of prefabs show may be different.</summary>
    public bool HasPrefabs => _prefabs != null;

    /// <summary>Makes the copy like the level was. All news have to be told, one after the other.</summary>
    public void TellTo(LevelDocument copy)
    {
        foreach (var _ in Telling(copy))
        {
        }
    }

    /// <summary>The same with a pause after every object, for whoever cannot do it all at once.</summary>
    public IEnumerable<object?> Telling(LevelDocument copy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        var registry = copy.Registry;
        foreach (var (id, components) in _objects.SelectMany(block => block))
        {
            yield return null;
            var exists = registry.TryGetEntity(id, out var entity);
            if (components == null)
            {
                registry.Destroy(entity);
                continue;
            }

            if (!exists)
            {
                entity = registry.Create(id);
            }
            else
            {
                foreach (var old in registry.GetComponents(entity))
                {
                    if (!components.Any(component => component.TypeName == old.TypeName))
                    {
                        registry.Apply(Change.ComponentRemoved(id, old.TypeName, old.Value));
                    }
                }
            }

            foreach (var component in components)
            {
                registry.Apply(Change.ComponentAdded(id, component.TypeName, component.Value));
            }
        }

        if (_prefabs != null)
        {
            copy.Prefabs.TakeOver(_prefabs, -1);
        }
    }
}
