//
// ScrollSteps.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map;

/// <summary>Decides whether scrolling is for the tool or for the view, and makes whole steps of it for the tool. See <see cref="Layer.Levels.Map.IMapTool.TakesScroll" />.</summary>
/// <remarks>
///     A movement of the fingers belongs to whom it began with, until the fingers are lifted and also while it glides on. So the
///     click that finishes something does not make the view jump, and what the view was doing does not end up in the tool.
/// </remarks>
public sealed class ScrollSteps
{
    /// <summary>How far two fingers slide on the touchpad for one step, in points.</summary>
    public const float PointsPerStep = 22;

    // Fingers that rest for this many seconds have finished.
    private const double Pause = 0.25;

    private double _since = double.MaxValue;
    private float _collected;
    private bool _isForTool;

    /// <summary>Whether the scrolling of this frame is not for the view.</summary>
    public bool IsTaken
    {
        get;
        private set;
    }

    /// <summary>The steps of this frame, positive when the fingers or the wheel went away from the hand.</summary>
    /// <param name="isWanted">Whether the tool can use them now.</param>
    /// <param name="input">Its wheel is marked as used when it is for the tool.</param>
    /// <param name="fingers">What happened on the touchpad.</param>
    public int Update(bool isWanted, InputFrame input, GestureSnapshot fingers)
    {
        _since += input.Time;
        IsTaken = false;
        var wheel = input.Raw.MouseScrollDelta;
        if (fingers.IsTouchpadScroll || fingers.PanDelta != Vector2.Zero)
        {
            if (fingers.HasBegun || _since > Pause)
            {
                (_isForTool, _collected) = (isWanted, 0);
            }

            _since = 0;
            IsTaken = _isForTool;
            input.ConsumeScroll(); // It is the same movement once more, for lists.
            return IsTaken && isWanted ? Collect((fingers.PanDelta.Y - fingers.GlideDelta.Y) / PointsPerStep, fingers.IsScrollInverted) : 0;
        }

        if (!isWanted || (wheel == Vector2.Zero && fingers.WheelNotches == 0))
        {
            return 0;
        }

        IsTaken = true;
        input.ConsumeScroll();
        if (fingers.WheelNotches != 0)
        {
            _collected = 0;
            return fingers.WheelNotches;
        }

        if (_since > Pause)
        {
            _collected = 0;
        }

        _since = 0;
        return Collect(wheel.Y != 0 || !input.Raw.IsShiftHeld() ? wheel.Y : wheel.X, fingers.IsScrollInverted);
    }

    private int Collect(float steps, bool isInverted)
    {
        steps = isInverted ? -steps : steps;
        if (steps * _collected < 0)
        {
            _collected = 0; // Turning back counts at once.
        }

        _collected += steps;
        // Ten times a tenth is a little less than one.
        var whole = MathF.Truncate(_collected + MathF.CopySign(1e-4f, _collected));
        _collected -= whole;
        return (int)whole;
    }
}
