//
// CountAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels.Operations;

/// <summary>
///     Marks the parameter of a shape that says of how many pieces it is made, such as the sides of a cylinder or the steps of stairs. While
///     the shape is drawn, a person can then change it by scrolling. One per operation, on an <see cref="int" />.
/// </summary>
/// <param name="least">The smallest number the operation takes.</param>
/// <param name="most">The largest one.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CountAttribute(int least, int most) : Attribute
{
    public int Least { get; } = least;

    public int Most { get; } = most;
}
