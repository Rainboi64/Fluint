//
// IViewportRegistry.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Collections.Generic;

namespace Fluint.Layer.Editor.Viewport;

/// <summary>
///     Knows every open viewport and which one is current. Panels that act on "the viewport" without living
///     inside one (the toolbox) use <see cref="Current" />.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface IViewportRegistry : IModule
{
    IReadOnlyList<IViewportContext> Viewports
    {
        get;
    }

    /// <summary>The viewport that had focus most recently, or the first one opened. <c>null</c> if none is open.</summary>
    IViewportContext Current
    {
        get;
    }

    void Register(IViewportContext viewport);

    void MarkCurrent(IViewportContext viewport);
}
