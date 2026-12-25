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

        var perRun = Enumerable.Range(0, values.Length).Where(i => script.Variables[i].Per == ScriptPer.Run).ToArray();

        // A frame is for one thread at a time, and making one is not free.
        var frames = new ConcurrentBag<ScriptFrame>();
        return (points, looks) =>
        {
            if (!frames.TryTake(out var frame))
            {
                frame = new ScriptFrame(run, program, [.. script.Variables.Select((variable, i) => Slot.For(variable.Type, values[i]))], new Array?[values.Length], new Array?[values.Length]) { Images = imageOf };
            }

            for (var i = 0; i < points.Length; i++)
            {
                frame.Begin(-1);
                foreach (var variable in perRun)
                {
                    frame.Slots[variable]!.Boxed = values[variable];
                }

                var point = points[i];
                var (color, roughness, metalness, bumps, glow, transparency) = code(frame, -1, 0, default, Pose.At(point.At), Pose.At(new Vector3(point.On.X, point.On.Y, 0)), Pose.At(point.Facing), point.Time);
                looks[i] = new ScriptLook(color, roughness, metalness, bumps, glow, transparency);
            }

            frames.Add(frame);
        };
    }
}
