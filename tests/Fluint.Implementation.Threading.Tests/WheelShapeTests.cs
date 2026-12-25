//
// WheelShapeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Numerics;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels;
using Xunit;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>Where the wheel is and what a direction means. What it does is tested with the whole window of the map editor.</summary>
public class WheelShapeTests
{
    private static readonly Vector2 Window = new(1000, 800);

    [Fact]
    public void EveryPlaceIsInTheDirectionOfItsName()
    {
        (WheelPlace, Vector2)[] all =
        [
            (WheelPlace.Up, new(0, -1)), (WheelPlace.UpRight, new(1, -1)), (WheelPlace.Right, new(1, 0)), (WheelPlace.DownRight, new(1, 1)),
            (WheelPlace.Down, new(0, 1)), (WheelPlace.DownLeft, new(-1, 1)), (WheelPlace.Left, new(-1, 0)), (WheelPlace.UpLeft, new(-1, -1))
        ];
        var middle = new Vector2(500, 400);
        foreach (var (place, way) in all)
        {
            // Also far outside of the wheel, and a little beside the exact direction.
            Assert.Equal(place, WheelShape.At(middle, middle + way * 30));
            Assert.Equal(place, WheelShape.At(middle, middle + way * 3000));
            Assert.Equal(place, WheelShape.At(middle, middle + Vector2.Transform(way * 60, Matrix3x2.CreateRotation(0.37f))));
            Assert.Equal(place, WheelShape.At(middle, middle + Vector2.Transform(way * 60, Matrix3x2.CreateRotation(-0.37f))));
            var angle = WheelShape.AngleOf(place);
            Assert.True(Vector2.Distance(Vector2.Normalize(way), new Vector2(MathF.Cos(angle), MathF.Sin(angle))) < 0.001f);
        }

        Assert.Null(WheelShape.At(middle, middle));
        Assert.Null(WheelShape.At(middle, middle + new Vector2(0, WheelShape.Middle - 1)));
    }

    [Fact]
    public void AllOfTheWheelIsInTheWindow()
    {
        var inside = new Vector2(500, 400);
        Assert.Equal(inside, WheelShape.Fit(inside, Vector2.Zero, Window));
        foreach (var at in new Vector2[] { new(0, 0), new(1000, 800), new(3, 400), new(500, 799), new(990, 5) })
        {
            var corner = new Vector2(20, 30);
            var middle = WheelShape.Fit(at + corner, corner, Window);
            Assert.InRange(middle.X, corner.X + WheelShape.Outer, corner.X + Window.X - WheelShape.Outer);
            Assert.InRange(middle.Y, corner.Y + WheelShape.Outer, corner.Y + Window.Y - WheelShape.Outer);
        }

        // In a window that is too small it is in the middle.
        Assert.Equal(new Vector2(50, 400), WheelShape.Fit(new Vector2(3, 400), Vector2.Zero, new Vector2(100, 800)));
    }
}
