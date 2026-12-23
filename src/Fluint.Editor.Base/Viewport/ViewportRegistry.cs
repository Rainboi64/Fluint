//
// ViewportRegistry.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Collections.Generic;
using Fluint.Layer.Editor.Viewport;

namespace Fluint.Editor.Base.Viewport;

public class ViewportRegistry : IViewportRegistry
{
    private readonly List<IViewportContext> _viewports = [];

    public IReadOnlyList<IViewportContext> Viewports => _viewports;

    public IViewportContext Current
    {
        get;
        private set;
    }

    public void Register(IViewportContext viewport)
    {
        if (viewport is null || _viewports.Contains(viewport))
        {
            return;
        }

        _viewports.Add(viewport);
        Current ??= viewport;
    }

    public void MarkCurrent(IViewportContext viewport)
    {
        if (_viewports.Contains(viewport))
        {
            Current = viewport;
        }
    }
}
