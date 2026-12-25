//
// MapWalk.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Values;

namespace Fluint.Layer.Levels.Map;

/// <summary>How somebody goes through a 3D view with the keys, without holding a mouse button.</summary>
public enum MapWalk
{
    /// <summary>Level, up and down through the air. Nothing stops them, not even a wall.</summary>
    Flying,

    /// <summary>On the floor, with walls, stairs and jumping.</summary>
    OnFoot
}

/// <summary>The size of somebody who walks through a level on foot.</summary>
public sealed record MapWalker(
    [Value("How high the eyes are above the floor.", Min = 0.3, Max = 10, Step = 0.05, Unit = "m")] float Eyes = 1.7f,
    [Value("The highest step that is walked up without jumping.", Title = "Step", Min = 0.05, Max = 2, Step = 0.05, Unit = "m")] float StepHeight = 0.45f,
    [Value("How high a jump goes.", Title = "Jump", Min = 0, Max = 20, Step = 0.05, Unit = "m")] float JumpHeight = 1.1f)
{
    /// <summary>From the feet to the top of the head: what fits under a ceiling.</summary>
    public float Height => Eyes + 0.1f;
}
