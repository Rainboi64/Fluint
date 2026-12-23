//
// ViewCursor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Runtime.CompilerServices;

namespace Fluint.Layer.Ecs;

/// <summary>A fixed list of up to four pools stored inline, so that building a view allocates nothing.</summary>
[InlineArray(ViewCursor.MaxPools)]
internal struct PoolList
{
    private Pool? _first;
}

[InlineArray(ViewCursor.MaxPools)]
internal struct PositionList
{
    private int _first;
}

/// <summary>The pools whose entities a view skips.</summary>
internal struct ExcludeSet
{
    public PoolList Pools;
    public int Count;

    public readonly ExcludeSet With(Pool pool)
    {
        if (Count == ViewCursor.MaxPools)
        {
            throw new InvalidOperationException($"A view supports at most {ViewCursor.MaxPools} excluded types.");
        }

        var copy = this;
        copy.Pools[copy.Count++] = pool;
        return copy;
    }
}

/// <summary>
///     The loop shared by every view: walk the smallest included pool backwards and keep the entities that the
///     other included pools contain and no excluded pool contains.
/// </summary>
internal struct ViewCursor
{
    public const int MaxPools = 4;

    private readonly Pool _driver;
    private readonly int _includeCount;
    private readonly Registry _registry;
    private ExcludeSet _exclude;
    private PoolList _include;
    private int _index;
    private PositionList _positions;
    private IterationScope? _scope;

    public ViewCursor(Registry registry, in PoolList include, int includeCount, in ExcludeSet exclude)
    {
        _registry = registry;
        _include = include;
        _includeCount = includeCount;
        _exclude = exclude;

        // Drive from the smallest pool: no entity outside it can match, so it gives the fewest candidates.
        var driver = _include[0]!;
        for (var i = 1; i < includeCount; i++)
        {
            if (_include[i]!.Count < driver.Count)
            {
                driver = _include[i]!;
            }
        }

        _driver = driver;
        _index = driver.Count;
        Current = default;

        // Freeze the included pools for the duration of the loop. Excluded pools stay free: they are only asked
        // "does this entity have you", once, at the moment the entity is reached.
        _scope = registry.RentScope();
        for (var i = 0; i < includeCount; i++)
        {
            _include[i]!.Lock(_scope);
        }
    }

    public Entity Current;

    /// <summary>Where the current entity's component sits in the dense array of the included pool number <paramref name="include" />.</summary>
    public readonly int Position(int include)
    {
        return _positions[include];
    }

    public bool MoveNext()
    {
        var scope = _scope;
        if (scope == null)
        {
            return false;
        }

        // Backwards, because removing the current entity moves the pool's last entry into its place, and when
        // walking backwards that entry has already been visited. Nothing is skipped and nothing is seen twice.
        while (--_index >= 0)
        {
            var entity = _driver.EntityAt(_index);
            if (!Matches(entity))
            {
                continue;
            }

            Current = entity;
            scope.Current = entity;
            return true;
        }

        Current = default;
        scope.Current = default;
        return false;
    }

    public void Dispose()
    {
        var scope = _scope;
        if (scope == null)
        {
            return;
        }

        _scope = null;
        for (var i = 0; i < _includeCount; i++)
        {
            _include[i]!.Unlock(scope);
        }

        _registry.ReturnScope(scope);
    }

    private bool Matches(Entity entity)
    {
        for (var i = 0; i < _includeCount; i++)
        {
            var pool = _include[i]!;
            int position;
            if (ReferenceEquals(pool, _driver))
            {
                position = _index;
            }
            else
            {
                position = pool.IndexOf(entity);
                if (position < 0)
                {
                    return false;
                }
            }

            _positions[i] = position;
        }

        for (var i = 0; i < _exclude.Count; i++)
        {
            if (_exclude.Pools[i]!.Contains(entity))
            {
                return false;
            }
        }

        return true;
    }
}
