//
// LevelCopying.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     A copy of a level that is under way, see <see cref="LevelDocument.BeginCopyToRead" />. Only what has to be read from the level itself is done on its thread, in
///     slices. The rest, which takes longer, can be done on another one.
/// </summary>
public sealed class LevelCopying
{
    // The clock is not asked after each one.
    private const int AtOnce = 256;

    private readonly LevelDocument _original;
    private readonly List<ComponentRecord> _components = [];
    private IEnumerator<ComponentRecord> _rest;
    private StableId[] _entities = [];
    private LevelDocument? _copy;
    private bool _knowsPrefabs;
    private long _revision;

    internal LevelCopying(LevelDocument original)
    {
        _original = original;
        _revision = original.Revision;
        _rest = original.Registry.SharedComponents().GetEnumerator();
    }

    /// <summary>Reads on, on the thread of the level. When the level has changed since the last time, it begins again.</summary>
    /// <param name="time">About how long it may take.</param>
    /// <returns>Whether all was read. The copy is then like the level is now, whatever happens to that afterwards.</returns>
    public bool Continue(TimeSpan time)
    {
        if (_copy != null)
        {
            return true;
        }

        if (_revision != _original.Revision)
        {
            _revision = _original.Revision;
            _components.Clear();
            _rest = _original.Registry.SharedComponents().GetEnumerator();
        }

        var clock = Stopwatch.StartNew();
        do
        {
            for (var i = 0; i < AtOnce; i++)
            {
                if (!_rest.MoveNext())
                {
                    TakeRest();
                    return true;
                }

                _components.Add(_rest.Current);
            }
        } while (clock.Elapsed < time);

        return false;
    }

    private void TakeRest()
    {
        _entities = _original.Registry.SharedEntities();
        _copy = new LevelDocument { IsCopy = true, Path = _original.Path };
        if (_original.Path == null)
        {
            _copy.IsPrefab = _original.IsPrefab;
        }

        // Neither ever changes what it has handed out.
        _copy.Growths.TakeOver(_original.Growths);
        _copy.Prefabs.TakeOver(_original.Prefabs, -1);
        _knowsPrefabs = _original.Prefabs.SeenDocument == _original.Revision;
    }

    /// <summary>Makes the copy, once, on any thread. All must have been read.</summary>
    public LevelDocument Finish()
    {
        var copy = _copy ?? throw new InvalidOperationException("The level was not read to its end yet.");
        copy.Registry.Load(RegistrySnapshot.Sorted(_entities, _components));
        _components.Clear();
        if (_knowsPrefabs)
        {
            copy.Prefabs.SeenDocument = copy.Revision;
        }

        return copy;
    }
}
