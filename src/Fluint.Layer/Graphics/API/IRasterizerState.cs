//
//
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Graphics.API;

public interface IRasterizerState : IDisposable
{
    CullMode CullMode
    {
        get;
    }

    FillMode FillMode
    {
        get;
    }

    /// <summary>
    ///     Whether geometry in front of the near plane or behind the far plane is cut off. Depth testing is not
    ///     configured here; see <see cref="IDepthStencilState" />.
    /// </summary>
    bool IsDepthClipEnabled
    {
        get;
    }

    bool IsScissorEnabled
    {
        get;
    }

    bool IsMultiSampleEnabled
    {
        get;
    }

    bool IsAntialiasedLineEnabled
    {
        get;
    }

    bool IsPolygonOffsetEnabled
    {
        get;
    }
}