//
// IStateStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Storage;

/// <summary>
///     A key/value store for state the program writes: one value per (scope, key).
///     The scope is a namespace that says who owns the key, for example <c>"editor.layout"</c>, so two modules
///     can both use a key called <c>"main"</c> without colliding.
/// </summary>
/// <remarks>
///     Values are stored as JSON, so any type that serialises to JSON can be stored. State is disposable by
///     design: a missing value, or one that no longer fits the requested type, reads as "not there" and the
///     caller falls back to its default.
/// </remarks>
public interface IStateStore
{
    /// <summary>
    ///     Reads a value. Returns false when there is none, or when the stored JSON does not fit
    ///     <typeparamref name="T" />.
    /// </summary>
    bool TryGet<T>(string scope, string key, out T value);

    /// <summary>
    ///     Reads a value, or returns <paramref name="fallback" /> when <see cref="TryGet{T}" /> would return false.
    /// </summary>
    T Get<T>(string scope, string key, T fallback);

    /// <summary>
    ///     Stores a value, replacing any previous one, and records the time of the write.
    /// </summary>
    void Set<T>(string scope, string key, T value);

    /// <summary>
    ///     Deletes a value. Returns true when there was one.
    /// </summary>
    bool Remove(string scope, string key);

    /// <summary>
    ///     The keys that exist in a scope, in alphabetical order.
    /// </summary>
    IReadOnlyList<string> Keys(string scope);

    /// <summary>
    ///     When the value was last written, or null when there is none.
    /// </summary>
    DateTimeOffset? UpdatedAt(string scope, string key);
}
