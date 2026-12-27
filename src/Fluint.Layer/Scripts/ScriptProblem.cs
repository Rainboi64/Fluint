//
// ScriptProblem.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Scripts;

/// <summary>Something that is wrong in a script.</summary>
/// <param name="Box">Where, or empty for the script itself. In a function: <c>function/box</c>.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Hint">What would be right.</param>
/// <param name="IsError">False when it works, but may not do what was meant.</param>
public sealed record ScriptProblem(string Box, string Message, string? Hint = null, bool IsError = true);
