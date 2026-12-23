//
// IStructuredBuffer.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     An array of structs a shader can index freely, instead of receiving one element per vertex. The line renderer
///     uses it to read both end points of a segment while it emits the six corners of the segment's quad.
///     <para>
///         Each API spells this differently: a buffer texture read with <c>texelFetch</c> in OpenGL 3.3, a
///         <c>StructuredBuffer&lt;T&gt;</c> in Direct3D, a plain buffer argument in Metal, a storage buffer in
///         Vulkan. The portable subset is what all of them can express: the element type must be made of 32-bit
///         floats and its size must be a multiple of 16 bytes (one <c>vec4</c>).
///     </para>
/// </summary>
public interface IStructuredBuffer : IDisposable
{
    /// <summary>
    ///     Uploads the first <paramref name="count" /> elements of <paramref name="data" /> immediately.
    /// </summary>
    void UpdateData<T>(T[] data, int count) where T : unmanaged;
}
