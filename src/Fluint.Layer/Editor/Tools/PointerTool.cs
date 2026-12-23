// 
// PointerTool.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.Editor.Viewport;

namespace Fluint.Layer.Editor.Tools;

/// <summary>A tool that does nothing: with it active, only camera navigation and shortcuts respond.</summary>
[Tool("Pointer Tool", "./assets/tools/pointer_48px.png")]
public class PointerTool : ITool
{
    public void Activate(IViewportContext context)
    {
    }

    public void Tick(IViewportContext context, InputFrame input)
    {
    }

    public void Deactivate(IViewportContext context)
    {
    }
}
