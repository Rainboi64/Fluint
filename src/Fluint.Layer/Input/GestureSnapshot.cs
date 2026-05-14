//
// GestureSnapshot.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Input;

public struct GestureSnapshot
{
    public float MagnificationDelta;  // pinch — positive = zoom in
    public float RotationDelta;       // radians — from NSRotationGestureRecognizer
    public Vector2 PanDelta;          // screen-space pixels
}
