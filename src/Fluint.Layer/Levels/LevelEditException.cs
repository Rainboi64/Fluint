//
// LevelEditException.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels;

/// <summary>
///     A request that cannot be done, explained for whoever made it. When an operation throws it, the operation's
///     changes are taken back.
/// </summary>
/// <remarks>
///     The message says what is wrong and <see cref="Hint" /> what would be right, because the reader may be an
///     agent that has to correct itself without further help. Mistakes in the program itself use the ordinary
///     exception types.
/// </remarks>
public sealed class LevelEditException : Exception
{
    /// <param name="code">A short fixed word for programs, for example <c>unknown_object</c>.</param>
    /// <param name="message">What is wrong, with the value that was given.</param>
    /// <param name="hint">What would be valid.</param>
    public LevelEditException(string code, string message, string? hint = null) : base(message)
    {
        Code = code;
        Hint = hint;
    }

    public string Code
    {
        get;
    }

    public string? Hint
    {
        get;
    }
}
