//
// RepeatRequests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Operations;

// Like TransformRequests.cs: the editor runs these again on every mouse move.

/// <summary>Shows objects several times.</summary>
public sealed record RepeatRequest
{
    [Description("Names or ids of objects or groups; \"@selection\" for what is selected. They stay normal objects, and all others follow them.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("How the others are arranged: one after the other, in rows on a floor, around an axis, or once more behind a mirror.")]
    public RepeatKind Kind
    {
        get;
        init;
    }

    [Description("How many there are, with the first: 1 to 10000 in all. In a grid: from west to east. 3 in a row or grid and 6 around an axis when left out.")]
    public int? Count
    {
        get;
        init;
    }

    [Description("In a grid: how many above each other. 1 when left out.")]
    public int? CountY
    {
        get;
        init;
    }

    [Description("In a grid: how many from north to south. 3 when left out.")]
    public int? CountZ
    {
        get;
        init;
    }

    [Description("In a row: the way from one to the next, in metres. In a grid: the distances from west to east, upwards and from north to south. Left out, they touch.")]
    public Vector3? Step
    {
        get;
        init;
    }

    [Description("Around an axis: the degrees from the first to the last, counter-clockwise when the axis points at you. 360, a full circle where the last is one step before the first, when left out.")]
    public float? Angle
    {
        get;
        init;
    }

    [Description("Around an axis: how much further along the axis each is than the one before, in metres, as in a spiral staircase. The angle is then from the first to the last, also when it is 360 or more.")]
    public float? Rise
    {
        get;
        init;
    }

    [Description("Around an axis: true only puts them there and does not turn them, like the cabins of a Ferris wheel.")]
    public bool? Upright
    {
        get;
        init;
    }

    [Description("A point on the axis or on the mirror. Left out, the axis is beside the first, to the west of it, and the mirror touches it.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("The direction of the axis, or the one that the mirror looks in. Left out, the axis goes up and the mirror looks east.")]
    public Vector3? Axis
    {
        get;
        init;
    }

    [Description("The name of the whole. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }
}

/// <summary>Changes the numbers of a repeat. Only what is given changes.</summary>
public sealed record SetRepeatRequest
{
    [Description("Name or id of the repeat; \"@selection\" for the one that is selected. Something in it stands for it too.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Another arrangement. What it needs and is not given is chosen as when it is new.")]
    public RepeatKind? Kind
    {
        get;
        init;
    }

    [Description("How many there are, with the first. In a grid: along its first side.")]
    public int? Count
    {
        get;
        init;
    }

    [Description("In a grid: how many above each other.")]
    public int? CountY
    {
        get;
        init;
    }

    [Description("In a grid: how many along its other side.")]
    public int? CountZ
    {
        get;
        init;
    }

    [Description("In a row: the way from one to the next, in the world. In a grid: the distances along its sides, which turn with it.")]
    public Vector3? Step
    {
        get;
        init;
    }

    [Description("Around an axis: the degrees from the first to the last. 360 is a full circle.")]
    public float? Angle
    {
        get;
        init;
    }

    [Description("Around an axis: how much further along the axis each is than the one before, in metres.")]
    public float? Rise
    {
        get;
        init;
    }

    [Description("Around an axis: true does not turn them.")]
    public bool? Upright
    {
        get;
        init;
    }

    [Description("Another point for the axis or the mirror. The first stays where it is, and the others move.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("Another direction for the axis or the mirror.")]
    public Vector3? Axis
    {
        get;
        init;
    }
}

/// <summary>Cuts a hole again in other places of the same solid.</summary>
public sealed record RepeatHolesRequest
{
    [Description("Name or id of the solid.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("A wall of the hole, by its id.")]
    public required FaceSelector Faces
    {
        get;
        init;
    }

    [Description("How the holes are arranged. Around an axis is what most round things need.")]
    public RepeatKind Kind
    {
        get;
        init;
    }

    [Description("How many holes there are then, with the first: at most 500 in all. In a grid: along the x of the solid. 3 in a row or grid and 6 around an axis when left out.")]
    public int? Count
    {
        get;
        init;
    }

    [Description("In a grid: how many along the y of the solid. 1 when left out.")]
    public int? CountY
    {
        get;
        init;
    }

    [Description("In a grid: how many along the z of the solid. 3 when left out, so a grid in a wall needs count_z 1.")]
    public int? CountZ
    {
        get;
        init;
    }

    [Description("In a row: the way from one to the next, in metres. In a grid: the distances along the x, y and z of the solid itself, which are those of the world when it was never turned.")]
    public Vector3? Step
    {
        get;
        init;
    }

    [Description("Around an axis: the degrees from the first to the last. 360, a full circle, when left out.")]
    public float? Angle
    {
        get;
        init;
    }

    [Description("A point on the axis or on the mirror. Left out, the axis goes through the middle of the solid, and the mirror touches the hole.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("The direction of the axis, or the one that the mirror looks in. Left out, the axis is the direction of the hole, and the mirror looks east.")]
    public Vector3? Axis
    {
        get;
        init;
    }
}
