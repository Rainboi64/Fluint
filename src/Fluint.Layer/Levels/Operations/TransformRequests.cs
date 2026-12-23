//
// TransformRequests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Operations;

// The parameters of the operations that the editor's user interface runs again on every mouse move. They are typed here
// so that a drag does not go through JSON. All other built-in operations declare their parameters in their own module,
// next to the operation; ask for them with ILevelEditor.ExecuteJson and look them up with GetOperations.

/// <summary>Moves objects.</summary>
public sealed record TranslateRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("How far, in metres as [east, up, south].")]
    public required Vector3 By
    {
        get;
        init;
    }
}

/// <summary>Turns objects about one axis.</summary>
public sealed record RotateRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The world axis to turn about.")]
    public LevelAxis Axis
    {
        get;
        init;
    } = LevelAxis.Y;

    [Description("The angle. Positive is counter-clockwise seen from the axis's positive end (from above for y).")]
    public required float Degrees
    {
        get;
        init;
    }

    [Description("The point that stays where it is. The middle of the objects when left out.")]
    public Vector3? Pivot
    {
        get;
        init;
    }
}

/// <summary>Scales objects. Solids get new vertices; there is no hidden scale factor.</summary>
public sealed record ScaleRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("Per axis; [2, 1, 1] doubles the east-west size. A negative number mirrors.")]
    public required Vector3 Factor
    {
        get;
        init;
    }

    [Description("The point that stays where it is. The middle of the objects when left out.")]
    public Vector3? Pivot
    {
        get;
        init;
    }
}

/// <summary>Stretches objects so that together they fill a box.</summary>
public sealed record ResizeRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("One corner of the box to fill, in metres as [x, y, z]. X is east, Y up, Z south.")]
    public required Vector3 Min
    {
        get;
        init;
    }

    [Description("The opposite corner, in metres.")]
    public required Vector3 Max
    {
        get;
        init;
    }
}
