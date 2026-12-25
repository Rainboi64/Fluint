//
// LooseRun.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>The loose things of one open level. All that has to outlive this module is in <see cref="LevelMotion" />; a new one of these goes on from there.</summary>
internal sealed class LooseRun(LevelDocument document, ConvexParts forms, ISolidTriangulator? triangulator, IMaterials? materials) : IDisposable
{
    private readonly LevelMotion _motion = document.Motion;
    private LoosePlan _plan = LoosePlan.Read(document, forms);
    private long _revision = document.ContentRevision;
    private bool _isNew = true;
    private World? _world;
    private (MovingPart Part, Double3 AtRest, Double3 Target)? _held;

    public LoosePlan Plan => _plan;

    public string? Update()
    {
        if (_isNew)
        {
            // Another version of this module has begun the run.
            _isNew = false;
            if (_motion.State != MotionState.Stopped && !_plan.Things.Select(thing => thing.Id).SequenceEqual(_motion.Parts.Where(part => part.IsLoose).Select(part => part.Id)))
            {
                return "The run was stopped, because something loose has changed.";
            }
        }

        if (_revision == document.ContentRevision)
        {
            return null;
        }

        _revision = document.ContentRevision;
        var before = _plan;
        _plan = LoosePlan.Read(document, forms);
        if (_motion.State == MotionState.Stopped)
        {
            return null;
        }

        if (!_plan.IsSame(before))
        {
            return "Everything was stopped and put back, because something loose was changed.";
        }

        if (!_plan.HasSameOthers(before))
        {
            Forget(); // Made again from where everything is now, with the new walls.
        }

        return null;
    }

    public IReadOnlyList<MovingPart> Begin()
    {
        End();
        return [.. _plan.Things.Select(thing => new MovingPart(thing.Id, thing.Objects, true))];
    }

    public bool CanMove => _plan.Things.Count > 0;

    public void Step()
    {
        if (_plan.Things.Count > 0)
        {
            Present().Step();
        }
    }

    public void Show()
    {
        _world?.Show();
    }

    public void End()
    {
        _held = null;
        Forget();
    }

    public bool Hold(MovingPart part, Double3 point, Double3 target)
    {
        var atRest = _held is { } held && held.Part == part ? held.AtRest : part.Motion.Back(point);
        _held = (part, atRest, target);
        return Present().Hold(part, atRest, target);
    }

    public void LetGo()
    {
        _held = null;
        _world?.LetGo();
    }

    public void Dispose()
    {
        Forget();
    }

    private void Forget()
    {
        _world?.Dispose();
        _world = null;
    }

    private World Present()
    {
        if (_world == null)
        {
            var known = new Dictionary<string, MaterialMatter>();
            _world = new World(_motion, _plan, forms, triangulator, name =>
            {
                if (!known.TryGetValue(name, out var matter))
                {
                    known.Add(name, matter = materials?.Find(name)?.TryGet(out MaterialMatter own) == true ? own : MaterialMatter.Usual);
                }

                return matter;
            }, document.IdOf, document.Values.SurfaceOf);
            if (_held is { } held)
            {
                _world.Hold(held.Part, held.AtRest, held.Target);
            }
        }

        return _world;
    }
}
