//
// IInputLayer.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using Fluint.Layer.Editor.Viewport;

namespace Fluint.Layer.Editor.Tools;

/// <summary>
///     Something that takes a turn at a viewport's input each frame: a gizmo, a tool, camera navigation.
///     The <see cref="IToolManager" /> decides the order of the turns.
/// </summary>
public interface IInputLayer
{
    void Tick(IViewportContext context, InputFrame input);
}
