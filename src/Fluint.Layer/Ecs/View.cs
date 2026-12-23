//
// View.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Ecs;

/// <summary>
///     The entities that have a <typeparamref name="T1" />, optionally without some other component types.
/// </summary>
/// <remarks>
///     <para>
///         A view stores nothing. It is a description of a query; <c>foreach</c> over it walks the pools directly
///         and allocates nothing. Each row gives the entity and a <c>ref</c> to each requested component.
///     </para>
///     <para>
///         <b>Order.</b> A view walks its smallest included pool from the newest entry to the oldest and skips the
///         entities that do not match. The order therefore depends on pool sizes and on earlier removals; sort
///         the result when you need a fixed order.
///     </para>
///     <para><b>What a loop body may do.</b> While the loop runs, the pools of the requested types are frozen:</para>
///     <list type="bullet">
///         <item>Allowed: write through the row's refs; <c>Set</c> or <c>Patch</c> a component that exists.</item>
///         <item>Allowed: remove any component from the current entity, or destroy the current entity.</item>
///         <item>Allowed: add or remove components of types the view does not request, on any entity. Excluded types count as "not requested".</item>
///         <item>Allowed: create entities.</item>
///         <item>Refused with an <see cref="System.InvalidOperationException" />: add a requested type to any entity, or remove a requested type from an entity other than the current one (which includes destroying such an entity).</item>
///     </list>
///     <para>
///         To make a refused change, collect the entities in a list and change them after the loop. The freeze ends
///         when the loop ends, also when it ends through <c>break</c> or an exception. After the current entity
///         loses a requested component, the row's ref to it must not be used any more.
///     </para>
/// </remarks>
public readonly struct View<T1> where T1 : struct
{
    private readonly Registry _registry;
    private readonly Pool<T1> _pool1;
    private readonly ExcludeSet _exclude;

    internal View(Registry registry, Pool<T1> pool1, ExcludeSet exclude)
    {
        _registry = registry;
        _pool1 = pool1;
        _exclude = exclude;
    }

    /// <summary>The same view, minus the entities that have a <typeparamref name="TExcluded" />.</summary>
    public View<T1> Exclude<TExcluded>() where TExcluded : struct
    {
        return new View<T1>(_registry, _pool1, _exclude.With(_registry.Pool<TExcluded>()));
    }

    public Enumerator GetEnumerator()
    {
        return new Enumerator(in this);
    }

    /// <summary>One matching entity and a reference to each requested component.</summary>
    public readonly ref struct Row
    {
        public readonly Entity Entity;

        /// <summary>The entity's <typeparamref name="T1" />, by reference.</summary>
        public readonly ref T1 Item1;

        internal Row(Entity entity, ref T1 item1)
        {
            Entity = entity;
            Item1 = ref item1;
        }
    }

    public ref struct Enumerator
    {
        private ViewCursor _cursor;
        private readonly Pool<T1> _pool1;

        internal Enumerator(scoped in View<T1> view)
        {
            _pool1 = view._pool1;
            var include = new PoolList();
            include[0] = view._pool1;
            _cursor = new ViewCursor(view._registry, in include, 1, in view._exclude);
        }

        public readonly Row Current => new(_cursor.Current, ref _pool1.At(_cursor.Position(0)));

        public bool MoveNext()
        {
            return _cursor.MoveNext();
        }

        /// <summary>Ends the freeze on the view's pools. <c>foreach</c> calls it, also on <c>break</c> and on an exception.</summary>
        public void Dispose()
        {
            _cursor.Dispose();
        }
    }
}

/// <summary>
///     The entities that have all of the 2 requested component types. The rules are those of
///     <see cref="View{T1}" />.
/// </summary>
public readonly struct View<T1, T2> where T1 : struct where T2 : struct
{
    private readonly Registry _registry;
    private readonly Pool<T1> _pool1;
    private readonly Pool<T2> _pool2;
    private readonly ExcludeSet _exclude;

    internal View(Registry registry, Pool<T1> pool1, Pool<T2> pool2, ExcludeSet exclude)
    {
        _registry = registry;
        _pool1 = pool1;
        _pool2 = pool2;
        _exclude = exclude;
    }

    /// <summary>The same view, minus the entities that have a <typeparamref name="TExcluded" />.</summary>
    public View<T1, T2> Exclude<TExcluded>() where TExcluded : struct
    {
        return new View<T1, T2>(_registry, _pool1, _pool2, _exclude.With(_registry.Pool<TExcluded>()));
    }

    public Enumerator GetEnumerator()
    {
        return new Enumerator(in this);
    }

    /// <summary>One matching entity and a reference to each requested component.</summary>
    public readonly ref struct Row
    {
        public readonly Entity Entity;

        /// <summary>The entity's <typeparamref name="T1" />, by reference.</summary>
        public readonly ref T1 Item1;

        /// <summary>The entity's <typeparamref name="T2" />, by reference.</summary>
        public readonly ref T2 Item2;

        internal Row(Entity entity, ref T1 item1, ref T2 item2)
        {
            Entity = entity;
            Item1 = ref item1;
            Item2 = ref item2;
        }
    }

    public ref struct Enumerator
    {
        private ViewCursor _cursor;
        private readonly Pool<T1> _pool1;
        private readonly Pool<T2> _pool2;

        internal Enumerator(scoped in View<T1, T2> view)
        {
            _pool1 = view._pool1;
            _pool2 = view._pool2;
            var include = new PoolList();
            include[0] = view._pool1;
            include[1] = view._pool2;
            _cursor = new ViewCursor(view._registry, in include, 2, in view._exclude);
        }

        public readonly Row Current => new(_cursor.Current, ref _pool1.At(_cursor.Position(0)), ref _pool2.At(_cursor.Position(1)));

        public bool MoveNext()
        {
            return _cursor.MoveNext();
        }

        /// <summary>Ends the freeze on the view's pools. <c>foreach</c> calls it, also on <c>break</c> and on an exception.</summary>
        public void Dispose()
        {
            _cursor.Dispose();
        }
    }
}

/// <summary>
///     The entities that have all of the 3 requested component types. The rules are those of
///     <see cref="View{T1}" />.
/// </summary>
public readonly struct View<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly Registry _registry;
    private readonly Pool<T1> _pool1;
    private readonly Pool<T2> _pool2;
    private readonly Pool<T3> _pool3;
    private readonly ExcludeSet _exclude;

    internal View(Registry registry, Pool<T1> pool1, Pool<T2> pool2, Pool<T3> pool3, ExcludeSet exclude)
    {
        _registry = registry;
        _pool1 = pool1;
        _pool2 = pool2;
        _pool3 = pool3;
        _exclude = exclude;
    }

    /// <summary>The same view, minus the entities that have a <typeparamref name="TExcluded" />.</summary>
    public View<T1, T2, T3> Exclude<TExcluded>() where TExcluded : struct
    {
        return new View<T1, T2, T3>(_registry, _pool1, _pool2, _pool3, _exclude.With(_registry.Pool<TExcluded>()));
    }

    public Enumerator GetEnumerator()
    {
        return new Enumerator(in this);
    }

    /// <summary>One matching entity and a reference to each requested component.</summary>
    public readonly ref struct Row
    {
        public readonly Entity Entity;

        /// <summary>The entity's <typeparamref name="T1" />, by reference.</summary>
        public readonly ref T1 Item1;

        /// <summary>The entity's <typeparamref name="T2" />, by reference.</summary>
        public readonly ref T2 Item2;

        /// <summary>The entity's <typeparamref name="T3" />, by reference.</summary>
        public readonly ref T3 Item3;

        internal Row(Entity entity, ref T1 item1, ref T2 item2, ref T3 item3)
        {
            Entity = entity;
            Item1 = ref item1;
            Item2 = ref item2;
            Item3 = ref item3;
        }
    }

    public ref struct Enumerator
    {
        private ViewCursor _cursor;
        private readonly Pool<T1> _pool1;
        private readonly Pool<T2> _pool2;
        private readonly Pool<T3> _pool3;

        internal Enumerator(scoped in View<T1, T2, T3> view)
        {
            _pool1 = view._pool1;
            _pool2 = view._pool2;
            _pool3 = view._pool3;
            var include = new PoolList();
            include[0] = view._pool1;
            include[1] = view._pool2;
            include[2] = view._pool3;
            _cursor = new ViewCursor(view._registry, in include, 3, in view._exclude);
        }

        public readonly Row Current => new(_cursor.Current, ref _pool1.At(_cursor.Position(0)), ref _pool2.At(_cursor.Position(1)), ref _pool3.At(_cursor.Position(2)));

        public bool MoveNext()
        {
            return _cursor.MoveNext();
        }

        /// <summary>Ends the freeze on the view's pools. <c>foreach</c> calls it, also on <c>break</c> and on an exception.</summary>
        public void Dispose()
        {
            _cursor.Dispose();
        }
    }
}

/// <summary>
///     The entities that have all of the 4 requested component types. The rules are those of
///     <see cref="View{T1}" />.
/// </summary>
public readonly struct View<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly Registry _registry;
    private readonly Pool<T1> _pool1;
    private readonly Pool<T2> _pool2;
    private readonly Pool<T3> _pool3;
    private readonly Pool<T4> _pool4;
    private readonly ExcludeSet _exclude;

    internal View(Registry registry, Pool<T1> pool1, Pool<T2> pool2, Pool<T3> pool3, Pool<T4> pool4, ExcludeSet exclude)
    {
        _registry = registry;
        _pool1 = pool1;
        _pool2 = pool2;
        _pool3 = pool3;
        _pool4 = pool4;
        _exclude = exclude;
    }

    /// <summary>The same view, minus the entities that have a <typeparamref name="TExcluded" />.</summary>
    public View<T1, T2, T3, T4> Exclude<TExcluded>() where TExcluded : struct
    {
        return new View<T1, T2, T3, T4>(_registry, _pool1, _pool2, _pool3, _pool4, _exclude.With(_registry.Pool<TExcluded>()));
    }

    public Enumerator GetEnumerator()
    {
        return new Enumerator(in this);
    }

    /// <summary>One matching entity and a reference to each requested component.</summary>
    public readonly ref struct Row
    {
        public readonly Entity Entity;

        /// <summary>The entity's <typeparamref name="T1" />, by reference.</summary>
        public readonly ref T1 Item1;

        /// <summary>The entity's <typeparamref name="T2" />, by reference.</summary>
        public readonly ref T2 Item2;

        /// <summary>The entity's <typeparamref name="T3" />, by reference.</summary>
        public readonly ref T3 Item3;

        /// <summary>The entity's <typeparamref name="T4" />, by reference.</summary>
        public readonly ref T4 Item4;

        internal Row(Entity entity, ref T1 item1, ref T2 item2, ref T3 item3, ref T4 item4)
        {
            Entity = entity;
            Item1 = ref item1;
            Item2 = ref item2;
            Item3 = ref item3;
            Item4 = ref item4;
        }
    }

    public ref struct Enumerator
    {
        private ViewCursor _cursor;
        private readonly Pool<T1> _pool1;
        private readonly Pool<T2> _pool2;
        private readonly Pool<T3> _pool3;
        private readonly Pool<T4> _pool4;

        internal Enumerator(scoped in View<T1, T2, T3, T4> view)
        {
            _pool1 = view._pool1;
            _pool2 = view._pool2;
            _pool3 = view._pool3;
            _pool4 = view._pool4;
            var include = new PoolList();
            include[0] = view._pool1;
            include[1] = view._pool2;
            include[2] = view._pool3;
            include[3] = view._pool4;
            _cursor = new ViewCursor(view._registry, in include, 4, in view._exclude);
        }

        public readonly Row Current => new(_cursor.Current, ref _pool1.At(_cursor.Position(0)), ref _pool2.At(_cursor.Position(1)), ref _pool3.At(_cursor.Position(2)), ref _pool4.At(_cursor.Position(3)));

        public bool MoveNext()
        {
            return _cursor.MoveNext();
        }

        /// <summary>Ends the freeze on the view's pools. <c>foreach</c> calls it, also on <c>break</c> and on an exception.</summary>
        public void Dispose()
        {
            _cursor.Dispose();
        }
    }
}
