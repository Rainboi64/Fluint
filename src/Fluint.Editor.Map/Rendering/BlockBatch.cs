//
// BlockBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Blocks by hand on the graphics card: their lines, their faces with an image, and those without.</summary>
internal sealed class BlockBatch(IGraphicsFactory factory) : IDisposable
{
    public LineBatch Lines
    {
        get;
    } = new(factory);

    public SkinBatch Skins
    {
        get;
    } = new(factory);

    public SkinBatch Plain
    {
        get;
    } = new(factory);

    public void Clear()
    {
        Lines.Clear();
        Skins.Clear();
        Plain.Clear();
    }

    public void Upload()
    {
        Lines.Upload();
        Skins.Upload();
        Plain.Upload();
    }

    public void Dispose()
    {
        Lines.Dispose();
        Skins.Dispose();
        Plain.Dispose();
    }
}
