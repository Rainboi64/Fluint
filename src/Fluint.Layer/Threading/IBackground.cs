//
// IBackground.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Threading;

/// <summary>Work beside the picture: the window goes on drawing while it is done.</summary>
/// <remarks>
///     Where there are threads, it runs on other ones. Where there is only one, as in the page of a browser, it is done in slices between
///     two pictures. So whoever has much to do gives it in small steps: a step that takes long makes such a picture late. The result is the
///     same in both. A step must not wait for something by other means than <see cref="IBackgroundWork.Wait" />, because with a single thread
///     nobody else could bring it.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IBackground : IModule
{
    /// <summary>Whether there are other threads at all. What cannot do without one of its own says so to the person, instead of starting it.</summary>
    bool HasThreads => true;

    /// <summary>Begins something, and returns at once. It can be called from everywhere.</summary>
    /// <param name="name">What it is, for whoever looks at the threads of the program.</param>
    /// <param name="step">Does one piece of the work and says whether there is more. Never called twice at the same time.</param>
    /// <param name="kind">What it needs.</param>
    IBackgroundWork Start(string name, Func<bool> step, BackgroundKind kind = BackgroundKind.Usual);
}

/// <summary>What some work needs from the threads it runs on.</summary>
public enum BackgroundKind
{
    /// <summary>Is over soon.</summary>
    Usual,

    /// <summary>Calls itself deeply, or may hang in code of somebody else: it keeps nobody else from working.</summary>
    Deep,

    /// <summary>Many of them, each may take long, and none is urgent. Two are done at a time, in the order in which they were begun.</summary>
    Patient
}

/// <summary>Something that was begun with <see cref="IBackground" />.</summary>
public interface IBackgroundWork
{
    /// <summary>Whether no step will run any more.</summary>
    bool HasEnded
    {
        get;
    }

    /// <summary>
    ///     Waits until it has ended. With a single thread this does the work itself, so it also ends there. Within a step of other work it may
    ///     come back earlier than <paramref name="patience" /> says, so that the next picture is not late.
    /// </summary>
    /// <param name="patience"><see cref="TimeSpan.MaxValue" /> for as long as it takes.</param>
    /// <returns>Whether it has ended.</returns>
    /// <remarks>A step that throws ends the work, and this throws the same.</remarks>
    bool Wait(TimeSpan patience);
}
