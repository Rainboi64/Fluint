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
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>The loose things of one open level. All that has to outlive this module is in <see cref="LevelMotion" />; a new one of these goes on from there.</summary>
internal sealed class LooseRun(LevelDocument document, ConvexParts forms, ISolidTriangulator? triangulator, IMatter matter, IMachines? machines, IAirflow? airflow) : IDisposable
{
    private readonly LevelMotion _motion = document.Motion;
    private LoosePlan _plan = LoosePlan.Read(document, forms, matter);
    private long _revision = document.ContentRevision;
    private (Air? Air, long Version) _air = (document.AirNow, document.Motion.PropertiesVersion);
    private bool _isNew = true;
    // Scripts have made something loose, so what stands still has to be known too.
    private bool _isWanted;
    private World? _world;

    // Whether a machine falls and rolls as a whole. It needs to know what stands still too.
    private (long Version, bool HasAny) _free = (-1, false);

    public LoosePlan Plan => _plan;

    /// <summary>What of the things that scripts have made loose does not work.</summary>
    public IReadOnlyList<LooseProblem> Problems => _world?.Problems ?? [];

    // A script can change it at any time.
    private Air? AirNow()
    {
        if (_air.Version != _motion.PropertiesVersion)
        {
            _air = (document.AirNow, _motion.PropertiesVersion);
        }

        return _air.Air;
    }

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
        _air = (document.AirNow, _motion.PropertiesVersion);
        var before = _plan;
        _plan = LoosePlan.Read(document, forms, matter, _isWanted);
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
        return [.. _plan.Things.Select(thing => new MovingPart(thing.Id, thing.Objects, true) { Copy = thing.Copy })];
    }

    public bool CanMove => _plan.Things.Count > 0;

    /// <summary>Makes one step, and says why time cannot go on, or null.</summary>
    public string? Step(long step)
    {
        if (_motion.LooseThings > 0 && !_isWanted)
        {
            _isWanted = true;
            if (_plan.Things.Count == 0)
            {
                _plan = LoosePlan.Read(document, forms, matter, true);
            }
        }

        return _plan.Things.Count > 0 || _motion.LooseThings > 0 || HasFree() ? Present().Step(AirNow(), (step - 0.5) * LevelMotion.TimeStep) : null;
    }

    private bool HasFree()
    {
        if (_free.Version != _motion.PartsVersion)
        {
            _free = (_motion.PartsVersion, _motion.Parts.Any(part => part.IsFree));
        }

        return _free.HasAny;
    }

    public void Show()
    {
        _world?.Show();
    }

    public void End()
    {
        _isWanted = false;
        Forget();
    }

    public void Dispose()
    {
        Forget();
    }

    /// <summary>What the air does now to each thing.</summary>
    public void AirOn(ICollection<AirTouch> touches)
    {
        if (_motion.State != MotionState.Stopped)
        {
            _world?.AirOn(_motion.Time, touches);
        }
    }

    /// <summary>Lets go of what the air sees of each thing. It is looked at again when it is needed.</summary>
    public void ForgetAir()
    {
        _world?.ForgetAir();
    }

    private void Forget()
    {
        _world?.Dispose();
        _world = null;
    }

    private World Present()
    {
        return _world ??= new World(_motion, _plan, forms, triangulator, matter, document.IdOf, entity => matter.PiecesOf(document, entity), document.Values.SurfaceOf, touching => machines?.StepTogether(document, touching), airflow);
    }
}
