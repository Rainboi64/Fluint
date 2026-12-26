//
// ScriptChecker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

public sealed class ScriptChecker : IScriptChecker
{
    public CheckedScript? Check(string path, ScriptDocument script, Func<string, ScriptDocument> load, out IReadOnlyList<ScriptProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(load);
        return Check(new Checking(path, script, load), out problems);
    }

    public ScriptReading Read(string path, ScriptDocument script, Func<string, ScriptDocument> load)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(load);
        var checking = new Checking(path, script, load);
        Check(checking, out var problems);
        return new ScriptReading(problems, checking.Pins());
    }

    private static CheckedScript? Check(Checking checking, out IReadOnlyList<ScriptProblem> problems)
    {
        try
        {
            var found = checking.Run(out var all);
            problems = all.ToArray();
            return found;
        }
        catch (InsufficientExecutionStackException)
        {
            problems = [new ScriptProblem("", "Its boxes go too deep into each other.", "Put some of them into a function, or keep a value in a variable.")];
            return null;
        }
    }
}
