//
// StillnessTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Numerics;
using Fluint.Machines.Bodies;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>What only trembles or rocks may fall asleep, and what goes somewhere may not, however slowly.</summary>
public class StillnessTests
{
    private const float Degree = MathF.PI / 180;

    // After how many steps it is known to stay, within a minute.
    private static int? StaysAfter(Func<float, (float Place, float Angle)> at)
    {
        var stillness = new Stillness();
        for (var step = 1; step <= 7200; step++)
        {
            var (place, angle) = at(step / 120f);
            // Far from the origin and turned, as it is in a level.
            if (stillness.Stays(new Vector3(-20, 5, 30 + place), Quaternion.CreateFromYawPitchRoll(0.3f, angle * Degree, 1)))
            {
                return step;
            }
        }

        return null;
    }

    private static float Wave(float seconds, float perSecond)
    {
        return MathF.Sin(seconds * perSecond * MathF.Tau);
    }

    [Fact]
    public void WhatLiesOrTrembles_StaysAfterASecond()
    {
        Assert.Equal(Stillness.Short + 1, StaysAfter(_ => (0, 0)));
        Assert.InRange(StaysAfter(time => (0.0008f * Wave(time, 13), 0.2f * Wave(time, 13)))!.Value, Stillness.Short, Stillness.Short + 60);
    }

    [Theory]
    [InlineData(1.5f)]
    [InlineData(4)]
    [InlineData(11)]
    public void WhatRocksAFewMillimetres_StaysAfterFourSeconds(float perSecond)
    {
        // As a block does that stands among others in a heap, on an edge of one of them.
        Assert.InRange(StaysAfter(time => (0.0025f * Wave(time, perSecond), 0.4f * Wave(time, perSecond)))!.Value, Stillness.Long, Stillness.Long + 120);
    }

    [Theory]
    [InlineData(0.0025f, 0)]
    [InlineData(-0.01f, 0)]
    [InlineData(0.1f, 0)]
    [InlineData(0, 0.6f)]
    [InlineData(0, -5)]
    public void WhatGoesOrTurnsSlowly_DoesNotStay(float speed, float turning)
    {
        Assert.Null(StaysAfter(time => (speed * time, turning * time)));
        Assert.Null(StaysAfter(time => (speed * time + 0.001f * Wave(time, 9), turning * time + 0.1f * Wave(time, 9)))); // And trembles.
    }

    [Fact]
    public void WhatSwingsFar_DoesNotStay()
    {
        Assert.Null(StaysAfter(time => (0.02f * Wave(time, 0.3f), 0)));
        Assert.Null(StaysAfter(time => (0, 4 * Wave(time, 0.3f))));
    }

    [Fact]
    public void WhatSomebodyMayMove_BeginsAgain()
    {
        var stillness = new Stillness();
        for (var i = 0; i < Stillness.Short; i++)
        {
            Assert.False(stillness.Stays(Vector3.One, Quaternion.Identity));
        }

        stillness.Forget();
        Assert.False(stillness.Stays(Vector3.One, Quaternion.Identity));
    }
}
