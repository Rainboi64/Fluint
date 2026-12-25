//
// Stillness.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Numerics;

namespace Fluint.Machines.Bodies;

/// <summary>Finds out whether something stays where it is although it is never quite still: it trembles, or it rocks to and fro.</summary>
/// <remarks>
///     What moves slowly in one direction leaves every place at some time. So something has to stay near a place for a second, and what goes further to and fro
///     has to do that for four seconds. Both let pass what is slower than 2 mm and half a degree in a second.
/// </remarks>
internal struct Stillness
{
    /// <summary>So many steps close to a place, or this many a little further around it.</summary>
    public const int Short = 120, Long = 480;

    // 2 mm and half a degree, 8 mm and two degrees. The angles as the cosine of half of them.
    private const float Close = 0.002f * 0.002f, CloseTurn = 0.99999048f, Around = 0.008f * 0.008f, AroundTurn = 0.9998477f;

    private Vector3 _place, _farPlace;
    private Quaternion _turn, _farTurn;
    private int _steps, _farSteps;

    /// <summary>Takes note of where it is after a step. True when it has stayed in its place for long enough.</summary>
    public bool Stays(Vector3 place, Quaternion turn)
    {
        if (IsAway(place, turn, _place, _turn, Close, CloseTurn))
        {
            (_place, _turn, _steps) = (place, turn, 0);
        }

        if (IsAway(place, turn, _farPlace, _farTurn, Around, AroundTurn))
        {
            (_farPlace, _farTurn, _farSteps) = (place, turn, 0);
        }

        return ++_steps > Short | ++_farSteps > Long;
    }

    /// <summary>As if it had come here just now.</summary>
    public void Forget()
    {
        this = default;
    }

    private static bool IsAway(Vector3 place, Quaternion turn, Vector3 from, Quaternion before, float way, float cos)
    {
        return Vector3.DistanceSquared(place, from) > way || MathF.Abs(Quaternion.Dot(turn, before)) < cos;
    }
}
