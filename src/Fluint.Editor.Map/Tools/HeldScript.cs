//
// HeldScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Editor.Map.Tools;

/// <summary>A script that is held as a brush. While the level plays, it is one more script in it, and Stop takes back what it did. Otherwise it builds into the level, and one stroke is one undo step.</summary>
internal sealed class HeldScript(IScriptRunner? runner, IFlowPlayer? player, ILevelScripts? scripts)
{
    private FlowTarget? _run;

    /// <summary>Presses it down.</summary>
    /// <returns>Whether it works.</returns>
    public bool Begin(IMapContext context, string path)
    {
        End();
        if (context.Document.Motion.State != MotionState.Stopped && scripts != null)
        {
            return true;
        }

        if (runner == null || player == null)
        {
            context.Say("Nothing can be painted with a script, because the module that runs scripts is not loaded.", true);
            return false;
        }

        try
        {
            var status = runner.Start(context.Session, new FlowStart { Path = path });
            _run = new FlowTarget(context.Document, status.Name, "script");
            return true;
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}", true);
            return false;
        }
    }

    /// <summary>Holds it somewhere, once for every picture.</summary>
    /// <returns>False when it does not go on.</returns>
    public bool Hold(IMapContext context, Brush brush, MapHit at)
    {
        var up = brush.Upright ? Vector3.UnitY : at.Direction;
        var signal = new ScriptSignal(ScriptSignal.Held) { Place = new Pose(at.Point, Pose.RotationFromAxes((Double3)up, new Double3(1, 0, 0))), Size = brush.Width / 2, Number = brush.Strength };
        if (_run is { } run)
        {
            return player!.Tell(run, signal) > 0;
        }

        try
        {
            scripts!.Hold(context.Document, brush.Script, PropertyMap.Empty, signal);
            return true;
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}", true);
            return false;
        }
    }

    /// <summary>Lets go of it.</summary>
    /// <param name="keep">False puts back what this stroke has built.</param>
    public void End(bool keep = true)
    {
        if (_run is { } run)
        {
            _run = null;
            player!.Stop(run, keep);
        }
    }
}
