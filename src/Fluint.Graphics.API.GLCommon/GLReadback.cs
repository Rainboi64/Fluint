//
// GLReadback.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Reads the texture itself, but only some frames later. By then the driver is done with what was drawn, or nearly.
///     When the card cannot follow, this is where it is waited for, and whoever looks at the clock notices it.
/// </summary>
internal sealed class GLReadback(GLDevice device) : IReadback
{
    // Drivers let the program be ahead by this much.
    private const int Later = 2;

    private long _frame;
    private TextureView _view;

    public bool IsAsked => _view != null;

    public double Milliseconds => 0;

    public void Ask(TextureView view)
    {
        if (IsAsked)
        {
            throw new InvalidOperationException("The pixels from before were not taken yet.");
        }

        (_view, _frame) = (view, device.Frames);
    }

    public byte[] Take(bool waits = false)
    {
        if (!IsAsked || (!waits && device.Frames - _frame < Later))
        {
            return null;
        }

        var pixels = device.ReadTexture(_view);
        _view = null;
        return pixels;
    }

    public void Dispose()
    {
        _view = null;
    }
}
