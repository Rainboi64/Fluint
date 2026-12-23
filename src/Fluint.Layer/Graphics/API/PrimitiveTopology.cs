//
// PrimitiveTopology.cs
//
// Copyright (C) 2021 Yaman Alhalabi

namespace Fluint.Layer.Graphics.API;

public enum PrimitiveTopology
{
    /// <summary>Every three vertices form one triangle.</summary>
    TriangleList,

    /// <summary>Every two vertices form one separate line segment.</summary>
    LineList,

    /// <summary>Each vertex after the first continues the line from the previous one.</summary>
    LineStrip
}
