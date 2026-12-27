//
// PageEventsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Windowing.Browser;
using Xunit;

namespace Fluint.Browser.Tests;

/// <summary>What a page has heard, dealt out frame by frame.</summary>
public class PageEventsTests
{
    private readonly PageEvents _events = new();

    private void Add(PageEvent what, double a = 0, double b = 0, double c = 0, double d = 0)
    {
        _events.Add([(double)what, a, b, c, d]);
    }

    private (bool Pressed, bool Held, bool Released) W
    {
        get
        {
            var state = _events.StateOf(Key.W);
            return (state.JustPressed, state.Held, state.JustReleased);
        }
    }

    [Fact]
    public void AKeyThatGoesDownAndUpBetweenTwoFrames_IsHeard()
    {
        Add(PageEvent.KeyDown, (int)Key.W);
        Add(PageEvent.KeyUp, (int)Key.W);
        _events.Next();
        Assert.Equal((true, true, false), W);
        _events.Next();
        Assert.Equal((false, false, true), W);
        _events.Next();
        Assert.Equal((false, false, false), W);
    }

    [Fact]
    public void ItIsQuietOnlyWhileNothingIsHeardAndNothingIsHeld()
    {
        _events.Next();
        Assert.True(_events.IsQuiet);
        Add(PageEvent.Move, 10, 0);
        _events.Next();
        Assert.False(_events.IsQuiet);
        Add(PageEvent.ButtonDown, (int)MouseButton.Left);
        _events.Next();
        _events.Next();
        Assert.False(_events.IsQuiet);
        Add(PageEvent.ButtonUp, (int)MouseButton.Left);
        _events.Next();
        Assert.False(_events.IsQuiet);
        _events.Next();
        Assert.True(_events.IsQuiet);
    }

    [Fact]
    public void WhatCameAfterAChange_WaitsWithIt()
    {
        // Pressed at 10, let go at 50: the drag must begin at 10.
        Add(PageEvent.Move, 10, 0);
        Add(PageEvent.ButtonDown, (int)MouseButton.Left);
        Add(PageEvent.Move, 50, 0, 40);
        Add(PageEvent.ButtonUp, (int)MouseButton.Left);
        Add(PageEvent.ButtonDown, (int)MouseButton.Left);
        _events.Next();
        Assert.True(_events.StateOf(MouseButton.Left).JustPressed);
        _events.Next();
        Assert.True(_events.StateOf(MouseButton.Left).JustReleased);
        Assert.Equal(50, _events.Pointer.X);
        _events.Next();
        Assert.True(_events.StateOf(MouseButton.Left).JustPressed);
    }

    [Fact]
    public void MovesOfOneFrameAddUp_AndAreGoneInTheNext()
    {
        Add(PageEvent.Move, 5, 5, 5, 5);
        Add(PageEvent.Move, 8, 9, 3, 4);
        Add(PageEvent.Wheel, 0, 1);
        Add(PageEvent.Wheel, 0, 0.5);
        _events.Next();
        Assert.Equal((new Vector2(8, 9), new Vector2(8, 9), new Vector2(0, 1.5f)), (_events.Pointer, _events.Moved, _events.Wheel));
        _events.Next();
        Assert.Equal((new Vector2(8, 9), new Vector2(8, 9), Vector2.Zero, Vector2.Zero), (_events.Pointer, _events.LastPointer, _events.Moved, _events.Wheel));
    }

    [Fact]
    public void AKeyThatIsHeldIsToldOnce()
    {
        for (var i = 0; i < 3; i++)
        {
            Add(PageEvent.KeyDown, (int)Key.W);
        }

        _events.Next();
        _events.Next();
        Assert.Equal((false, true, false), W);
    }

    [Fact]
    public void WhenThePageLosesTheKeyboard_NothingStaysDown()
    {
        Add(PageEvent.KeyDown, (int)Key.W);
        Add(PageEvent.ButtonDown, (int)MouseButton.Right);
        Add(PageEvent.LetGoOfAll);
        _events.Next();
        Assert.True(W.Pressed);
        _events.Next();
        Assert.True(W.Released);
        Assert.True(_events.StateOf(MouseButton.Right).JustReleased);
    }

    [Fact]
    public void TwoFingersSlideAndPinch()
    {
        Add(PageEvent.Kind, 1);
        Add(PageEvent.Slide, 0, 0, 1);
        Add(PageEvent.Slide, 3, 4);
        Add(PageEvent.Pinch, 0.1, 0.2);
        Add(PageEvent.Pinch, 0.1, 0);
        _events.Next();
        var fingers = _events.Fingers;
        Assert.True(fingers is { HasBegun: true, IsTouchpadScroll: true } && _events.IsTouch);
        Assert.Equal(new Vector2(3, 4), fingers.PanDelta);
        Assert.Equal((0.2f, 0.2f), (fingers.MagnificationDelta, fingers.RotationDelta));
        Add(PageEvent.Kind);
        _events.Next();
        Assert.Equal(default, _events.Fingers);
        Assert.False(_events.IsTouch);
    }

    [Fact]
    public void TheKeysOfThePageAreThoseOfFluint()
    {
        // The numbers in window.js.
        Assert.Equal((32, 65, 90, 48, 256, 257, 262, 265, 340, 343, 96),
            ((int)Key.Space, (int)Key.A, (int)Key.Z, (int)Key.D0, (int)Key.Escape, (int)Key.Enter, (int)Key.Right, (int)Key.Up, (int)Key.LeftShift, (int)Key.LeftSuper, (int)Key.GraveAccent));
    }

    [Fact]
    public void LettersComeInTheirOrder_AlsoThoseBeyondSixteenBits()
    {
        foreach (var letter in "aé🏠".EnumerateRunes())
        {
            Add(PageEvent.Text, letter.Value);
        }

        _events.Next();
        Assert.Equal("aé🏠", _events.Text);
    }
}
