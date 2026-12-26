//
// LevelRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;

namespace Fluint.Machines.Runner;

/// <summary>Keeps the time of every level that runs, and asks the movers for one step after the other: first the joints, then what they push.</summary>
public sealed class LevelRunner(ModulePacket packet) : ILevelRunner
{
    // More than this and the window would stand still, so everything becomes slower instead.
    private static readonly TimeSpan LongestTurn = TimeSpan.FromMilliseconds(8);

    private readonly ConditionalWeakTable<LevelDocument, Clock> _clocks = [];

    /// <summary>The time on the wall. After a swap of this module it begins anew, which nobody notices.</summary>
    private sealed class Clock
    {
        public long At = Stopwatch.GetTimestamp();
        public double Owed;

        /// <summary>Until then the window has the time for itself.</summary>
        public long RestsUntil;
    }

    // Asked for late, because the movers know the runner too. One that is not there is left out.
    private IReadOnlyList<IMover> Movers
    {
        get
        {
            var movers = new List<IMover>(3);
            if (packet.IsRegistered(typeof(ILevelScripts)))
            {
                movers.Add(packet.GetSingleton<ILevelScripts>());
            }

            if (packet.IsRegistered(typeof(IMachines)))
            {
                movers.Add(packet.GetSingleton<IMachines>());
            }

            if (packet.IsRegistered(typeof(ILooseThings)))
            {
                movers.Add(packet.GetSingleton<ILooseThings>());
            }

            return movers;
        }
    }

    public void Update(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Update(document, Movers);
    }

    private static void Update(LevelDocument document, IReadOnlyList<IMover> movers)
    {
        string? reason = null;
        foreach (var mover in movers)
        {
            reason = mover.Update(document) is { } own ? reason ?? own : reason;
        }

        if (reason != null && document.Motion.State != MotionState.Stopped)
        {
            End(document, movers, reason);
        }
    }

    private static void End(LevelDocument document, IReadOnlyList<IMover> movers, string? message = null)
    {
        foreach (var mover in movers)
        {
            mover.End(document);
        }

        document.Motion.End(message);
    }

    public void Begin(LevelDocument document)
    {
        var movers = Movers;
        Update(document, movers);
        Begin(document, movers);
    }

    private static void Begin(LevelDocument document, IReadOnlyList<IMover> movers)
    {
        if (document.Motion.State != MotionState.Stopped)
        {
            return;
        }

        var parts = new List<MovingPart>();
        foreach (var mover in movers)
        {
            parts.AddRange(mover.Begin(document));
        }

        document.Motion.Begin(parts);
        Show(document, movers, 0);
    }

    public void Play(LevelDocument document)
    {
        var movers = Movers;
        Update(document, movers);
        Prepare(document, movers);
        document.Motion.Continue(true);
        var clock = _clocks.GetOrCreateValue(document);
        (clock.At, clock.Owed, clock.RestsUntil) = (Stopwatch.GetTimestamp(), 0, 0);
    }

    public void Pause(LevelDocument document)
    {
        Update(document);
        if (document.Motion.State != MotionState.Stopped)
        {
            document.Motion.Continue(false);
        }
    }

    public void Stop(LevelDocument document)
    {
        var movers = Movers;
        Update(document, movers);
        End(document, movers);
    }

    // Everything that has to be right before time can go on.
    private static void Prepare(LevelDocument document, IReadOnlyList<IMover> movers)
    {
        var wasStopped = document.Motion.State == MotionState.Stopped;
        Begin(document, movers);
        try
        {
            var canMove = false;
            foreach (var mover in movers)
            {
                canMove |= mover.CanMove(document);
            }

            if (!canMove)
            {
                throw HasJoints(document)
                    ? new LevelEditException("nothing_moves", "The joints in this level leave nothing free to move, nothing is loose, and no object has a script.", "machine-check says which joints hold each other. A hinge or a slider (create_joint) lets a part move.")
                    : new LevelEditException("nothing_moves", "Nothing in this level would move.", "Mark something that should fall (set_loose), join two parts and give the joint a motor (create_joint), or give something a script (add_script).");
            }
        }
        catch (LevelEditException) when (wasStopped)
        {
            End(document, movers);
            throw;
        }
    }

    private static bool HasJoints(LevelDocument document)
    {
        foreach (var _ in document.Registry.View<Joint>())
        {
            return true;
        }

        return false;
    }

    public void Follow(LevelDocument document)
    {
        // In nearly every level nothing runs, and this is asked before every picture.
        if (document.Motion.State == MotionState.Stopped)
        {
            return;
        }

        var movers = Movers;
        Update(document, movers);
        if (document.Motion.State != MotionState.Playing)
        {
            return;
        }

        var clock = _clocks.GetOrCreateValue(document);
        var now = Stopwatch.GetTimestamp();
        if (now < clock.RestsUntil)
        {
            return;
        }

        clock.Owed += Stopwatch.GetElapsedTime(clock.At, now).TotalSeconds;
        clock.At = now;
        var steps = (long)(clock.Owed / LevelMotion.TimeStep);
        if (steps <= 0)
        {
            return;
        }

        clock.Owed -= steps * LevelMotion.TimeStep;
        var step = document.Motion.Step;
        string? stuck = null;
        for (; steps > 0 && stuck == null; steps--)
        {
            stuck = Advance(document, movers, ref step);
            var spent = Stopwatch.GetElapsedTime(now);
            if (spent > LongestTurn)
            {
                // A single step can be much too long, and nothing can end it early. As long as it held up the window beyond its turn, so long the window
                // then goes on alone: the mouse and the camera stay usable, and the run gets slower.
                clock.Owed = 0;
                clock.RestsUntil = Stopwatch.GetTimestamp() + (long)((spent - LongestTurn).TotalSeconds * Stopwatch.Frequency);
                break;
            }
        }

        Show(document, movers, step);
        if (stuck != null)
        {
            document.Motion.Continue(false, stuck);
        }
    }

    public void RunTo(LevelDocument document, double seconds, CancellationToken stop = default)
    {
        Run(document, seconds, TimeSpan.MaxValue, stop);
    }

    public bool RunTowards(LevelDocument document, double seconds, TimeSpan atMost)
    {
        return Run(document, seconds, atMost, default);
    }

    private static bool IsOver(long since, TimeSpan atMost)
    {
        return atMost != TimeSpan.MaxValue && Stopwatch.GetElapsedTime(since) > atMost;
    }

    private bool Run(LevelDocument document, double seconds, TimeSpan atMost, CancellationToken stop)
    {
        var began = Stopwatch.GetTimestamp();
        if (!(seconds >= 0) || seconds > 1e7)
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"The time is {seconds} s."), "Use 0 or more seconds.");
        }

        var (movers, motion) = (Movers, document.Motion);
        Update(document, movers);
        var target = (long)Math.Round(seconds / LevelMotion.TimeStep);
        KeyMoment[] pressed = [];
        if (motion.State != MotionState.Stopped && target < motion.Step)
        {
            pressed = [.. motion.KeyMoments.Where(moment => moment.Step <= target)]; // What was pressed later is forgotten.
            End(document, movers);
        }

        Prepare(document, movers);
        foreach (var moment in pressed)
        {
            motion.Plan(moment);
        }

        motion.Continue(false);
        var step = motion.Step;
        while (step < target && !stop.IsCancellationRequested)
        {
            if (Advance(document, movers, ref step) is { } stuck)
            {
                Show(document, movers, step);
                motion.Continue(false, stuck);
                throw new LevelEditException("stuck", stuck, "Stop puts everything back.");
            }

            if (IsOver(began, atMost))
            {
                break;
            }
        }

        Show(document, movers, step);
        stop.ThrowIfCancellationRequested();
        return step >= target;
    }

    private static string? Advance(LevelDocument document, IReadOnlyList<IMover> movers, ref long step)
    {
        var motion = document.Motion;
        motion.BeginStep();
        motion.BeInStep(true);
        try
        {
            if (HeldKeys.Carry(document, step, movers) is { } refused)
            {
                return After(step + 1, refused);
            }

            foreach (var mover in movers)
            {
                if (mover.Step(document, step + 1) is { } stuck)
                {
                    return After(step + 1, stuck);
                }
            }

            foreach (var mover in movers)
            {
                if (mover.Finish(document, step + 1) is { } stuck)
                {
                    return After(step + 1, stuck);
                }
            }
        }
        finally
        {
            motion.BeInStep(false);
        }

        step++;
        return null;

        static string After(long step, string stuck)
        {
            return string.Create(CultureInfo.InvariantCulture, $"After {step * LevelMotion.TimeStep:0.###} s: {stuck}");
        }
    }

    private static void Show(LevelDocument document, IReadOnlyList<IMover> movers, long step)
    {
        foreach (var mover in movers)
        {
            mover.Show(document);
        }

        document.Motion.Show(step);
    }
}
