// 
// CameraToolState.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools;

public class CameraToolState : IState
{
    public readonly IMouseCapture MouseCapture;

    /// <summary>This viewport's fly-navigation operation; see CameraTool.</summary>
    public IModalOperation Fly;

    public bool IsOrbiting;
    public Vector3 OrbitTarget;
    public float OrbitDistance;
    public int LastCaptureX;
    public int LastCaptureY;

    public CameraToolState(IMouseCapture mouseCapture)
    {
        MouseCapture = mouseCapture;
    }
}