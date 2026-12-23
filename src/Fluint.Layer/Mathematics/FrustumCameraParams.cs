//
// FrustumCameraParams.cs
//
// Derived from SharpDX.Mathematics, which is in turn derived from SlimMath.
// Copyright (c) 2010-2014 SharpDX - Alexandre Mutel
// Copyright (c) 2007-2011 SlimDX Group
// Modifications Copyright (C) 2021 Yaman Alhalabi
// MIT licensed; the original notices are in THIRD-PARTY-NOTICES.md.
//

using System.Runtime.InteropServices;

namespace Fluint.Layer.Mathematics;

/// <summary>
///     Frustum camera parameters.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FrustumCameraParams
{
    /// <summary>
    ///     Position of the camera.
    /// </summary>
    public Vector3 Position;

    /// <summary>
    ///     Looking at direction of the camera.
    /// </summary>
    public Vector3 LookAtDir;

    /// <summary>
    ///     Up direction.
    /// </summary>
    public Vector3 UpDir;

    /// <summary>
    ///     Field of view.
    /// </summary>
    public float FOV;

    /// <summary>
    ///     Z near distance.
    /// </summary>
    public float ZNear;

    /// <summary>
    ///     Z far distance.
    /// </summary>
    public float ZFar;

    /// <summary>
    ///     Aspect ratio.
    /// </summary>
    public float AspectRatio;
}