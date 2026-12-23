//
// LambdaThread.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.SDK;

/// <summary>
///     Which thread a lambda's <see cref="ILambda.Run" /> executes on.
/// </summary>
public enum LambdaThread
{
    /// <summary>
    ///     The main thread, between two frames. The default: the lambda may read and change editor state
    ///     (geometry, windows, UI, OpenGL) without locks, because nothing else touches that state meanwhile.
    ///     It must return quickly, since the window is frozen until it does.
    /// </summary>
    Main,

    /// <summary>
    ///     The thread that issued the command (the console's, or a script's). For lambdas that wait: sleeping,
    ///     network or file IO, running other lambdas. Such a lambda must not touch editor state directly; it
    ///     hands that part to <see cref="Fluint.Layer.Threading.IMainThreadDispatcher" />.
    /// </summary>
    Caller
}

/// <summary>
///     Overrides the thread a lambda runs on. Without it a lambda runs on <see cref="LambdaThread.Main" />.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class LambdaThreadAttribute : Attribute
{
    public LambdaThreadAttribute(LambdaThread thread)
    {
        Thread = thread;
    }

    public LambdaThread Thread
    {
        get;
    }
}
