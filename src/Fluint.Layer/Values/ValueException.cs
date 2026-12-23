//
// ValueException.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Values;

/// <summary>A value that is not allowed, or a type whose values cannot be described. The message says what would be right.</summary>
public sealed class ValueException(string message) : Exception(message);
