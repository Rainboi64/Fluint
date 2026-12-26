//
// Blown.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Numerics;
using BepuPhysics;
using BepuUtilities;

namespace Fluint.Machines.Bodies;

/// <summary>How much faster the air makes each loose thing during a step. It works evenly all the time, as the weight does, so that what flies straight on does not go up and down in each step.</summary>
internal sealed class Blown
{
    private readonly List<(Vector3 Faster, Vector3 Turning)> _byHandle = [];
    private Simulation? _simulation;

    /// <summary>Whether there is any air. Otherwise nothing of this is asked.</summary>
    public bool IsBlowing { get; private set; }

    public void Use(Simulation simulation)
    {
        _simulation = simulation;
    }

    /// <summary>Forgets the step before.</summary>
    public void Clear(bool isBlowing)
    {
        _byHandle.Clear();
        IsBlowing = isBlowing;
    }

    /// <param name="handle">Which thing.</param>
    /// <param name="faster">In m/s².</param>
    /// <param name="turning">In radians per second, each second.</param>
    public void Set(BodyHandle handle, Vector3 faster, Vector3 turning)
    {
        while (_byHandle.Count <= handle.Value)
        {
            _byHandle.Add(default);
        }

        _byHandle[handle.Value] = (faster, turning);
    }

    public void Push(Vector<int> bodies, Vector<float> time, ref BodyVelocityWide speed)
    {
        ref var active = ref _simulation!.Bodies.ActiveSet;
        for (var lane = 0; lane < Vector<int>.Count; lane++)
        {
            var index = bodies[lane];
            if (index < 0 || index >= active.Count || active.IndexToHandle[index].Value >= _byHandle.Count)
            {
                continue;
            }

            var (faster, turning) = _byHandle[active.IndexToHandle[index].Value];
            Vector3Wide.ReadSlot(ref speed.Linear, lane, out var linear);
            Vector3Wide.ReadSlot(ref speed.Angular, lane, out var angular);
            Vector3Wide.WriteSlot(linear + faster * time[lane], lane, ref speed.Linear);
            Vector3Wide.WriteSlot(angular + turning * time[lane], lane, ref speed.Angular);
        }
    }
}
