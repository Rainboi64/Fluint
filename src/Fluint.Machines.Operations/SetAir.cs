//
// SetAir.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Operations;

/// <summary>Gives a level air, or changes it.</summary>
public sealed record SetAirRequest
{
    [Description("false takes the air away: everything falls as on the moon.")]
    public bool Air
    {
        get;
        init;
    } = true;

    [Description("How thick it is in kg/m³. 1.225 at the sea, which is what a level gets that has no air yet, 0.5 on a high mountain. Water has 1000.")]
    public float? Density
    {
        get;
        init;
    }

    [Description("Where the wind goes and how fast, in m/s as [x, y, z]. [5, 0, 0] is a fresh wind to the east, [0, 0, 0] none.")]
    public Vector3? Wind
    {
        get;
        init;
    }

    [Description("How much faster the wind is at the height of a gust, in m/s. 0 for a wind that is always the same.")]
    public float? Gust
    {
        get;
        init;
    }

    [Description("The time from one gust to the next, in seconds.")]
    public float? Every
    {
        get;
        init;
    }
}

public sealed class SetAir : LevelOperation<SetAirRequest>
{
    private const float Thinnest = 0.001f, Thickest = 1000;

    public override string Name => "set_air";

    public override string Description =>
        "Gives the level air, or changes it. What is loose, and every machine that feels its weight, then feels the air by its shape: each outer face is pushed by how fast it moves against the air, at which angle and how large it is. So a plate falls slower than a stone, a wing carries, a propeller pulls and the wind turns a windmill. There is no special object for any of these. Without air, which is how a level begins, nothing is slowed down.";

    protected override void Execute(SetAirRequest request, IEditContext context)
    {
        var (document, entry) = (context.Document, context.Document.AirEntry());
        if (!request.Air)
        {
            if (request.Density != null || request.Wind != null || request.Gust != null || request.Every != null)
            {
                throw new LevelEditException("invalid_air", "A level without air has no wind and no thickness.", "Leave out \"air\": false to change the air.");
            }

            if (entry is { } known)
            {
                context.Delete(known);
            }

            return;
        }

        var before = document.Air ?? Air.Usual;
        var after = new Air(request.Density ?? before.Density, request.Wind ?? before.Wind, request.Gust ?? before.Gust, request.Every ?? before.Every);
        if (!(after.Density is >= Thinnest and <= Thickest))
        {
            throw new LevelEditException("out_of_range", $"The air can be {Thinnest} to {Thickest} kg/m³ thick.", "At the sea it is 1.225. \"air\": false takes it away.");
        }

        if (!(after.Wind.Length() + after.Gust <= Air.FastestWind && after.Gust >= 0))
        {
            throw new LevelEditException("out_of_range", $"The wind can be up to {Air.FastestWind} m/s fast, with its gusts.");
        }

        if (!(after.Every is >= 0.5f and <= 600))
        {
            throw new LevelEditException("out_of_range", "From one gust to the next it takes 0.5 to 600 seconds.");
        }

        if (after.Gust > 0 && after.Wind == Vector3.Zero)
        {
            if (request.Gust > 0)
            {
                throw new LevelEditException("no_wind", "A gust makes the wind faster, and there is no wind.", "Set \"wind\" too. A very slow one is enough to say where the gusts go.");
            }

            after = after with { Gust = 0 };
        }

        context.Set(entry ?? context.CreateSetting(), after);
    }
}
