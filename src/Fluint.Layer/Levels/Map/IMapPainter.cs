//
// IMapPainter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Draws a tool's lines, handles and labels over one view. It is the canvas of the panel with that view, so screen
///     positions and sizes are in points from the view's top-left corner.
/// </summary>
public interface IMapPainter : ICanvas
{
    MapView View
    {
        get;
    }

    /// <summary>A line in the world. Drawn over everything else.</summary>
    void Line(Vector3 from, Vector3 to, CanvasColor color, float width = 1.5f);
}
