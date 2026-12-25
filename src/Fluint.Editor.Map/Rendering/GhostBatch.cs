//
// GhostBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Editor.Map.Others;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What others are still writing, on the graphics card. Apart from the level, which is not copied again when only this changes.</summary>
internal sealed class GhostBatch(ShapeStore shapes, IGraphicsFactory factory) : IDisposable
{
    // Enough to see a form, and little enough to see that it is not there yet.
    private const float Fill = 0.42f;

    private int _version;

    public LineBatch Blocks
    {
        get;
    } = new(factory);

    public ThingBatch Things
    {
        get;
    } = new(shapes, factory, true);

    public bool IsEmpty => Blocks.LineCorners == 0 && Things.Count == 0;

    /// <returns>Whether there is something else to draw now.</returns>
    public bool Update(IReadOnlyList<Ghost> ghosts, int version)
    {
        if (version == _version)
        {
            return false;
        }

        _version = version;
        Blocks.Clear();
        Things.Clear();
        foreach (var (item, color, look) in ghosts)
        {
            var (width, fill) = look == GhostLook.Coming ? (1.4f, Fill) : (1.8f, 0);
            if (item.Shape is { } shape)
            {
                Things.Add(new Thing(shape, item.Pose, color, width, ThingLook.Plain, new Vector4(Palette.Rgb(color), fill)));
                continue;
            }

            LevelGeometry.AddLines(Blocks, item, color, width);
            foreach (var face in fill > 0 ? item.Faces : [])
            {
                LevelGeometry.AddFace(Blocks, item, face, new Vector4(Palette.Shade(Palette.Rgb(color), face.Normal), fill));
            }
        }

        Blocks.Upload();
        shapes.Upload();
        Things.Upload();
        return true;
    }

    public void Dispose()
    {
        Blocks.Dispose();
        Things.Dispose();
    }
}
