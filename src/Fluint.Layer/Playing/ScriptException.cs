//
// ScriptException.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Playing;

/// <summary>Something in a script that ends the run: a box that did something it may not do, or a limit.</summary>
/// <param name="box">The box, or the port, where it happened.</param>
/// <param name="message">What was wrong.</param>
/// <param name="hint">What would be right.</param>
public sealed class ScriptException(string box, string message, string? hint = null) : Exception(message)
{
    public string Box
    {
        get;
    } = box;

    public string? Hint
    {
        get;
    } = hint;
}
