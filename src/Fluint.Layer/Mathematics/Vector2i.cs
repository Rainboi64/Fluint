//
// Vector2i.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Mathematics;

public struct Vector2i : IEquatable<Vector2i>
{
    public int X;
    public int Y;

    public Vector2i(int value)
    {
        X = value;
        Y = value;
    }

    public Vector2i(int x, int y)
    {
        X = x;
        Y = y;
    }

    public readonly bool Equals(Vector2i other)
    {
        return other.X == X && other.Y == Y;
    }

    public override bool Equals(object obj)
    {
        return obj is Vector2i && Equals((Vector2i)obj);
    }

    public override readonly int GetHashCode()
    {
        return base.GetHashCode();
    }

    public static bool operator ==(Vector2i left, Vector2i right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(Vector2i left, Vector2i right)
    {
        return !(left == right);
    }

    public readonly Vector2 ToVector2()
    {
        return new Vector2(X, Y);
    } 
    
    public readonly System.Numerics.Vector2 ToNumericsVector2()
    {
        return new System.Numerics.Vector2(X, Y);
    } 
    
    public override readonly string ToString()
    {
        return $"({X}, {Y})";
    }
}