//
// ScriptSurfaceCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

using SurfaceCode = Func<IStrongBox[], Vector3, Vector3, Vector3, double, (ScriptColor Color, double Roughness, double Metalness, double Bumps, double Glow, double Transparency)>;

/// <summary>Makes machine code of surfaces: <see cref="BodyCompiler" /> writes it, and .NET turns it into code as it does with C#.</summary>
public sealed class ScriptSurfaceCompiler : IScriptSurfaces
{
    public ScriptLooks Compile(CheckedScript script, PropertyMap settings, Func<string, ImagePixels?> imageOf)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(settings);
        if (script.Surface < 0)
        {
            throw new ArgumentException($"\"{script.Path}\" has no surface.", nameof(script));
        }

        object[] values = [.. script.Variables.Select(variable => settings[variable.Name] is { } json && variable.IsSetting ? ScriptTypes.Read(variable.Type, json) ?? variable.Default : variable.Default)];
        var code = (SurfaceCode)new ScriptCode(script, values, imageOf).FunctionFor(script.Surface);
        var perRun = Enumerable.Range(0, values.Length).Where(i => script.Variables[i].Per == ScriptPer.Run).ToArray();

        // The variables of a run are for one thread at a time.
        var runs = new ConcurrentBag<IStrongBox[]>();
        return (points, looks) =>
        {
            if (!runs.TryTake(out var run))
            {
                run = [.. values.Select(value => (IStrongBox)Activator.CreateInstance(typeof(StrongBox<>).MakeGenericType(value.GetType()))!)];
            }

            for (var i = 0; i < points.Length; i++)
            {
                foreach (var variable in perRun)
                {
                    run[variable].Value = values[variable];
                }

                var point = points[i];
                var (color, roughness, metalness, bumps, glow, transparency) = code(run, point.At, new Vector3(point.On, 0), point.Facing, point.Time);
                looks[i] = new ScriptLook(color, roughness, metalness, bumps, glow, transparency);
            }

            runs.Add(run);
        };
    }
}

/// <summary>A script while it becomes code, with the values that its settings have.</summary>
internal sealed class ScriptCode(CheckedScript script, object[] values, Func<string, ImagePixels?> imageOf)
{
    private readonly Delegate?[] _functions = new Delegate?[script.Functions.Length];

    public CheckedScript Script => script;

    /// <summary>What every variable starts with.</summary>
    public object[] Values => values;

    /// <summary>The code of a function, after that of those it calls. None ever calls itself.</summary>
    public Delegate FunctionFor(int index)
    {
        return _functions[index] ??= BodyCompiler.Compile(this, script.Functions[index]);
    }

    public ImagePixels? ImageOf(string path)
    {
        return imageOf(path);
    }
}
