//
// ScriptChecker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>Knows the boxes there are and checks scripts with them.</summary>
public sealed class ScriptChecker(ModulePacket packet, IItemProperties? properties = null) : IScriptChecker
{
    private readonly InstancedView<Dictionary<string, BoxMethod>> _methods = packet.ViewInstances(BoxMethod.Find);

    public IReadOnlyList<ScriptBoxInfo> GetBoxes()
    {
        // Arrays, because others keep this while the engine is replaced: the compiler gives [..] a type of the module it is in.
        return ScriptOperations.All.Select(operation => new ScriptBoxInfo(operation.Name, operation.About, operation.Inputs, operation.Outputs, operation.Then ?? [], operation.OnlyCalculates, false))
            .Append(PropertyBoxes.Info).Concat(ScriptSurfaces.Boxes).Concat(_methods.Value.Values.Select(method => method.Info)).Select(info => info with
            {
                Inputs = info.Inputs.Select(input => input with { Choices = input.Choices?.ToArray() }).ToArray(), Outputs = info.Outputs.ToArray(), Then = info.Then.ToArray()
            }).OrderBy(info => info.Name, StringComparer.Ordinal).ToArray();
    }

    public CheckedScript? Check(string path, ScriptDocument script, Func<string, ScriptDocument> load, RunLimits limits, out IReadOnlyList<ScriptProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(limits);
        return new Checking(_methods.Value, path, script, load, limits, properties).Run(out problems);
    }

    public ScriptReading Read(string path, ScriptDocument script, Func<string, ScriptDocument> load, RunLimits limits)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(limits);
        var checking = new Checking(_methods.Value, path, script, load, limits, properties);
        IReadOnlyList<ScriptProblem> problems;
        try
        {
            checking.Run(out problems);
        }
        catch (InsufficientExecutionStackException)
        {
            problems = [new ScriptProblem("", "Its boxes go too deep into each other.", "Put some of them into a function, or keep a value in a variable.")];
        }

        return new ScriptReading(problems.ToArray(), checking.Pins());
    }
}
