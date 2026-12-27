//
// WheelShapeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Input;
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
        foreach (var (place, way) in all)
        {
            // Also far outside of the wheel, and a little beside the exact direction.
            Assert.Equal(place, WheelShape.At(way * 30));
            Assert.Equal(place, WheelShape.At(way * 3000));
            Assert.Equal(place, WheelShape.At(Vector2.Transform(way * 60, Matrix3x2.CreateRotation(0.37f))));
            Assert.Equal(place, WheelShape.At(Vector2.Transform(way * 60, Matrix3x2.CreateRotation(-0.37f))));
            var angle = WheelShape.AngleOf(place);
            Assert.True(Vector2.Distance(Vector2.Normalize(way), new Vector2(MathF.Cos(angle), MathF.Sin(angle))) < 0.001f);
        }

        Assert.Null(WheelShape.At(Vector2.Zero));
        Assert.Null(WheelShape.At(new Vector2(0, WheelShape.Middle - 1)));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 1)]
    [InlineData(9, 4)]
    [InlineData(12, 11)]
    public void WhatIsUsedMostIsStraightOn_AndEachHasADirectionOfItsOwn(int count, int usual)
    {
        List<WheelSlice> behind = [.. Enumerable.Range(0, count).Select(index => new WheelSlice($"{index}", "", Key.Unknown, () => { }) { IsUsual = index == usual })];
        foreach (var place in Enum.GetValues<WheelPlace>())
        {
            var straight = WheelShape.AngleOf(place);
            Assert.Equal(usual, WheelShape.Behind(Way(straight, 170), place, behind, false));
            Assert.Equal(usual, WheelShape.Behind(Way(straight, 3000), place, behind, false));
            for (var i = 0; i < count; i++)
            {
                Assert.Equal(i, WheelShape.Behind(Way(WheelShape.AngleOf(place, behind, i), 170), place, behind, true));
            }

            // At the edge it opens only when the hand goes over it, and then it stays open a little farther in.
            Assert.Null(WheelShape.Behind(Way(straight, WheelShape.Outer - 5), place, behind, false));
            Assert.Equal(usual, WheelShape.Behind(Way(straight, WheelShape.Outer - 5), place, behind, true));
            Assert.Null(WheelShape.Behind(Way(straight, WheelShape.Outer - 20), place, behind, true));
        }

        static Vector2 Way(float angle, float length)
        {
            return new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * length;
        }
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

    [Fact]
    public void WhatStandsBelowItIsInTheWindow_AndOutsideOfTheRing()
    {
        var middle = WheelShape.Fit(new Vector2(500, 799), Vector2.Zero, Window, WheelShape.FanOuter, true);
        for (var i = 0; i < 2; i++)
        {
            var at = WheelShape.AsideOf(i, 2);
            Assert.Equal(i, WheelShape.AsideUnder(at, 2));
            Assert.True(at.Length() - WheelShape.AsideHeight / 2 > WheelShape.FanOuter);
            Assert.True(middle.Y + at.Y + WheelShape.AsideHeight / 2 <= Window.Y);
        }

        Assert.Null(WheelShape.AsideUnder(new Vector2(0, WheelShape.FanOuter), 2));
        Assert.Null(WheelShape.AsideUnder(WheelShape.AsideOf(0, 2), 0));
    }

    [Fact]
    public void ThoseBelowTakeNoPlaceOnTheRing_AndTheirLettersComeFirst()
    {
        var content = new WheelContent(new WheelOffer("", [
            new WheelSlice("a", "A", Key.V, () => { }) { Place = WheelPlace.DownLeft }, new WheelSlice("b", "B", Key.B, () => { }) { Place = WheelPlace.Down },
            new WheelSlice("view", "View", Key.V, null) { Place = WheelPlace.DownLeft, IsAside = true }, new WheelSlice("top", "Top", Key.T, () => { }) { Behind = "view" }
        ]));
        Assert.Equal([("b", Key.B), ("a", Key.Unknown)], content.Ring.Select(slice => (slice.Id, slice.Letter)));
        Assert.Equal(["view"], content.Aside.Select(slice => slice.Id));
        Assert.Equal(["V T", "B"], content.Ways().Select(way => string.Join(' ', way.Letters)));
    }

    [Fact]
    public void AMessageBelowStaysReadable_WhenThereIsRoomAbove()
    {
        var (window, line) = (new Vector2(1600, 900), (new Vector2(600, 840), new Vector2(1000, 870)));
        Assert.Equal(840 - WheelShape.AsideAt - WheelShape.AsideHeight / 2 - 4, WheelShape.Fit(new Vector2(800, 880), Vector2.Zero, window, WheelShape.FanOuter, true, line).Y);
        // Beside it and above it nothing changes.
        Assert.Equal(WheelShape.Fit(new Vector2(300, 880), Vector2.Zero, window, WheelShape.FanOuter, true), WheelShape.Fit(new Vector2(300, 880), Vector2.Zero, window, WheelShape.FanOuter, true, line));
        Assert.Equal(new Vector2(800, 400), WheelShape.Fit(new Vector2(800, 400), Vector2.Zero, window, WheelShape.FanOuter, true, line));
        var low = new Vector2(1600, 480);
        Assert.Equal(WheelShape.Fit(new Vector2(800, 400), Vector2.Zero, low, WheelShape.FanOuter, true),
            WheelShape.Fit(new Vector2(800, 400), Vector2.Zero, low, WheelShape.FanOuter, true, (new Vector2(600, 420), new Vector2(1000, 450))));
    }
}
