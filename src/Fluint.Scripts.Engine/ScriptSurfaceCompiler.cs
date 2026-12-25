//
// ScriptSurfaceCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using Fluint.Layer.Configuration;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

using SurfaceCode = Func<ScriptFrame, int, ulong, PieceName, Pose, Pose, Pose, double, (ScriptColor Color, double Roughness, double Metalness, double Bumps, double Glow, double Transparency)>;

/// <summary>Calculates surfaces with the same code as everything else in scripts.</summary>
public sealed class ScriptSurfaceCompiler(ICoreScheduler scheduler, IConfigurationManager? configuration = null) : IScriptSurfaces
{
    public ScriptLooks Compile(CheckedScript script, PropertyMap settings, Func<string, ImagePixels?> imageOf)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(settings);
        if (script.Surface < 0)
        {
            throw new ArgumentException($"\"{script.Path}\" has no surface.", nameof(script));
        }

        var program = ScriptCompiler.Compile(script);
        var code = (SurfaceCode)program.Functions[0];
        var run = new ScriptSimulation(null!, null, 0, PropertyMap.Empty, RunLimits.For(null, configuration), scheduler, 1, CancellationToken.None);
        var values = script.Variables.Select(variable => settings[variable.Name] is { } json && variable.IsSetting ? ScriptTypes.Read(variable.Type, json) ?? variable.Default : variable.Default).ToArray();

        // Values of the level that nobody has there are what the script says they start with.
        var defaults = values.Select(value => value switch
        {
            double number => number,
            int whole => whole,
            true => 1,
            _ => 0.0
        }).ToArray();
        var once = Enumerable.Range(0, values.Length).Where(i => script.Variables[i] is { IsShared: true, Per: ScriptPer.Script }).ToArray();
        var perRun = Enumerable.Range(0, values.Length).Where(i => script.Variables[i].Per == ScriptPer.Run).ToArray();

        // A frame is for one thread at a time, and making one is not free.
        var frames = new ConcurrentBag<ScriptFrame>();
        return (points, looks, valueOf) =>
        {
            if (!frames.TryTake(out var frame))
            {
                var at = new Point();
                frame = new ScriptFrame(run, program, [.. script.Variables.Select((variable, i) => Slot.For(variable.Type, values[i]))], new Array?[values.Length], new Array?[values.Length]) 
                {
                    Images = imageOf, At = at, AtPoint = variable => at.ValueOf?.Invoke(script.Variables[variable].Name, at.Place) ?? defaults[variable]
                };
            }

            frame.At!.ValueOf = valueOf;
            foreach (var variable in once)
            {
                frame.Slots[variable]!.Boxed = Typed(script.Variables[variable].Type, valueOf?.Invoke(script.Variables[variable].Name, default) ?? defaults[variable]);
            }

            for (var i = 0; i < points.Length; i++)
            {
                frame.Begin(-1);
                foreach (var variable in perRun)
                {
                    frame.Slots[variable]!.Boxed = values[variable];
                }

                var point = points[i];
                frame.At!.Place = point.At;
                var (color, roughness, metalness, bumps, glow, transparency) = code(frame, -1, 0, default, Pose.At(point.At), Pose.At(new Vector3(point.On.X, point.On.Y, 0)), Pose.At(point.Facing), point.Time);
                looks[i] = new ScriptLook(color, roughness, metalness, bumps, glow, transparency);
            }

            frame.At.ValueOf = null;
            frames.Add(frame);
        };
    }

    private static object Typed(ScriptType type, double value)
    {
        return type == ScriptTypes.Truth ? value >= 0.5 : type == ScriptTypes.Whole ? ScriptMath.ToWhole(value) : value;
    }

    /// <summary>Where a surface is looked at.</summary>
    internal sealed class Point
    {
        public Vector3 Place;
        public Func<string, Vector3, double?>? ValueOf;
    }
}
