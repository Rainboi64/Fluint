//
// WalkBody.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Walking;

/// <summary>Somebody on foot in the level: they stand, walk, fall and jump, and nothing in the level notices.</summary>
/// <remarks>It moves in steps of the same length, whatever the pictures need, so it goes equally far and high on every computer. What is shown is between the last two steps.</remarks>
internal sealed class WalkBody(MapScene scene)
{
    /// <summary>Half of the narrowest door that somebody fits through, in metres.</summary>
    public const float Radius = 0.3f;

    // How far to look for a free floor, to the side and in all, when somebody begins to walk inside of something.
    private const float SearchAside = 3, SearchReach = 8;

    private const float Step = 1 / 120f, Gravity = 20, Fastest = 50;

    // Steeper than 50 degrees, one slides down.
    private const float Steepest = 0.643f;
    private const float SlideSpeed = 3;

    // In the air only low edges are stepped over.
    private const float AirKnee = 0.25f;

    // The shortest way after which a wall is looked for again, and how far a wall can push somebody in one step.
    private const float Stride = 0.1f;

    // How quickly the feet follow the keys and the eyes follow the feet on stairs, in seconds.
    private const float Ease = 0.06f, AirEase = 0.3f, EyeEase = 0.07f;

    private const float Near = 0.5f, Reach = 2;

    private readonly WalkGround _ground = new(scene);
    private MapWalker _size = new();
    private Vector3 _feet, _before, _speed;
    private float _fall, _lag, _lagBefore, _left;
    private bool _isStanding, _jumps;
    private (SceneObject Item, Vector3 At, int Version)? _on;

    /// <summary>Whether it stands on something.</summary>
    public bool IsStanding => _isStanding;

    /// <summary>Where the feet are.</summary>
    public Vector3 Feet => _feet;

    /// <summary>Where the eyes are in this picture.</summary>
    public Vector3 Eyes
    {
        get
        {
            var part = _left / Step;
            return Vector3.Lerp(_before, _feet, part) + new Vector3(0, _size.Eyes - (_lagBefore + (_lag - _lagBefore) * part), 0);
        }
    }

    /// <summary>Puts it where somebody looks from. In the air it then falls. When there is no space it goes to the nearest free floor.</summary>
    /// <returns>False when there is none, or nothing to fall on.</returns>
    public bool TryStand(Vector3 eyes, MapWalker size)
    {
        _size = size;
        (_speed, _fall, _lag, _lagBefore, _left, _jumps, _on, _isStanding) = (default, 0, 0, 0, 0, false, null, false);
        _ground.Around(eyes, SearchAside + Near, SearchAside + Reach);
        var feet = eyes - new Vector3(0, size.Eyes, 0);
        if (!_ground.IsSolid(eyes) && _ground.Under(eyes.X, eyes.Z, eyes.Y) is { } below)
        {
            feet.Y = Math.Max(feet.Y, below.Height);
            var there = feet;
            if (_ground.PushOut(ref there, feet.Y + size.StepHeight, feet.Y + size.Height, Radius) && Vector3.Distance(there, feet) <= Radius && Fits(there))
            {
                (_feet, _before) = (there, there);
                _lag = _lagBefore = there.Y + size.Eyes - eyes.Y; // Whoever was close to the floor gets up, and is not up at once.
                return true;
            }
        }

        var (best, nearest) = ((Vector3?)null, SearchReach);
        for (var ring = 0; ring * 0.25f <= SearchAside; ring++)
        {
            for (var i = 0; i < (ring == 0 ? 1 : 16); i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / 16);
                var (x, z) = (eyes.X + cos * ring * 0.25f, eyes.Z + sin * ring * 0.25f);
                foreach (var floor in _ground.FloorsAt(x, z))
                {
                    var at = new Vector3(x, floor.Height, z);
                    var distance = Vector3.Distance(at + new Vector3(0, size.Eyes, 0), eyes);
                    if (distance < nearest && floor.Normal.Y >= Steepest && Fits(at))
                    {
                        (best, nearest) = (at, distance);
                    }
                }
            }
        }

        (_feet, _before) = (best ?? feet, best ?? feet);
        return best != null;
    }

    /// <summary>Time goes by.</summary>
    /// <param name="seconds">Since the last picture.</param>
    /// <param name="wish">How somebody wants to move over the floor, in metres per second.</param>
    /// <param name="jumps">Whether they jump now.</param>
    /// <param name="size">How large they are.</param>
    /// <returns>False when there is nothing left to stand on or to fall to.</returns>
    public bool Update(float seconds, Vector3 wish, bool jumps, MapWalker size)
    {
        _size = size;
        _jumps |= jumps && _isStanding;
        if (_isStanding && !_jumps && wish == Vector3.Zero && _speed == Vector3.Zero && _lag == 0 && !_ground.IsOld)
        {
            (_before, _lagBefore, _left) = (_feet, 0, 0);
            return true; // Nothing moves, so nothing has to be looked at.
        }

        Ride();
        _left += seconds;
        while (_left >= Step)
        {
            _left -= Step;
            (_before, _lagBefore) = (_feet, _lag);
            _ground.Around(_feet, Near, Reach);
            if (!Move(wish))
            {
                return false;
            }
        }

        return true;
    }

    // What one stands on takes one along.
    private void Ride()
    {
        if (_on is not var (item, _, version) || version == item.Version)
        {
            return;
        }

        if (item.Shape != null)
        {
            var by = item.Pose.Position + Turned.By(item.Pose.Rotation, _on.Value.At) - _feet;
            if (by.Length() < 1)
            {
                (_feet, _before) = (_feet + by, _before + by); // Further than that it did not move, it was put somewhere else.
            }
        }

        _on = _on.Value with { Version = item.Version };
    }

    private bool Move(Vector3 wish)
    {
        _speed += (wish - _speed) * (1 - MathF.Exp(-Step / (_isStanding ? Ease : AirEase)));
        _speed = wish == Vector3.Zero && _speed.Length() < 0.01f ? Vector3.Zero : _speed;
        if (_jumps)
        {
            (_fall, _isStanding, _jumps) = (MathF.Sqrt(2 * Gravity * _size.JumpHeight), false, false);
        }

        var way = _speed * Step;
        var parts = Math.Max(1, (int)MathF.Ceiling(way.Length() / Stride));
        for (var i = 0; i < parts; i++)
        {
            Aside(way / parts);
        }

        _lag *= MathF.Exp(-Step / EyeEase);
        _lag = Math.Abs(_lag) < 1e-4f ? 0 : _lag;
        if (_isStanding && _ground.Under(_feet.X, _feet.Z, _feet.Y + _size.StepHeight) is { } floor && floor.Height >= _feet.Y - _size.StepHeight - 1e-3f && floor.Normal.Y >= Steepest)
        {
            _lag += floor.Height - _feet.Y;
            _feet.Y = floor.Height;
            Remember(floor);
            return true;
        }

        _fall = _isStanding ? 0 : _fall;
        _isStanding = false;
        return Fall();
    }

    private bool Fall()
    {
        var height = _feet.Y + _fall * Step - Gravity * Step * Step / 2;
        _fall = Math.Max(_fall - Gravity * Step, -Fastest);
        if (height > _feet.Y && _ground.Over(_feet.X, _feet.Z, _feet.Y + AirKnee) is var ceiling && height + _size.Height > ceiling)
        {
            (height, _fall) = (Math.Max(ceiling - _size.Height, Math.Min(_feet.Y, height)), 0);
        }

        if (_ground.Under(_feet.X, _feet.Z, Math.Max(_feet.Y, height) + Math.Min(AirKnee, _size.StepHeight)) is not { } floor)
        {
            return false;
        }

        if (height > floor.Height || (_fall > 0 && floor.Height <= _feet.Y))
        {
            _feet.Y = height;
            return true;
        }

        _lag += Math.Max(floor.Height - _feet.Y, 0);
        (_feet.Y, _fall) = (floor.Height, 0);
        if (floor.Normal.Y >= Steepest)
        {
            _isStanding = true;
            Remember(floor);
        }
        else
        {
            _speed = Vector3.Normalize(new Vector3(floor.Normal.X, 0, floor.Normal.Z)) * SlideSpeed;
        }

        return true;
    }

    // Along a wall when it is not possible straight on, and where the ceiling is too low not at all.
    private void Aside(Vector3 way)
    {
        if (Go(way) || (way.X != 0 && Go(new Vector3(way.X, 0, 0))) || (way.Z != 0 && Go(new Vector3(0, 0, way.Z))))
        {
            return;
        }

        _speed = Vector3.Zero;
    }

    private bool Go(Vector3 way)
    {
        var knee = _isStanding ? _size.StepHeight : Math.Min(AirKnee, _size.StepHeight);
        var to = _feet + way;
        var there = to;
        if (!_ground.PushOut(ref there, _feet.Y + knee, _feet.Y + _size.Height, Radius))
        {
            return false;
        }

        // Something that has come from the side pushes one away, but not all at once.
        var push = there - to;
        there = push.Length() > Stride ? to + push * (Stride / push.Length()) : there;
        var height = _isStanding && _ground.Under(there.X, there.Z, _feet.Y + knee) is { } floor ? Math.Max(floor.Height, _feet.Y) : _feet.Y;
        if (way != Vector3.Zero && _ground.Over(there.X, there.Z, height + 0.05f) - height < _size.Height)
        {
            return false;
        }

        _feet = there;
        return true;
    }

    private void Remember(WalkGround.Floor floor)
    {
        _on = floor.Item is { Shape: not null } item ? (item, Turned.Back(item.Pose.Rotation, _feet - item.Pose.Position), item.Version) : null;
    }

    private bool Fits(Vector3 feet)
    {
        var there = feet;
        return _ground.PushOut(ref there, feet.Y + _size.StepHeight, feet.Y + _size.Height, Radius) && Vector3.Distance(there, feet) < 0.01f
               && !_ground.IsSolid(feet + new Vector3(0, 0.05f, 0)) && _ground.Over(feet.X, feet.Z, feet.Y + 0.05f) - feet.Y >= _size.Height;
    }
}
