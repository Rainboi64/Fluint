// 
// ITool.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.Editor.Viewport;

namespace Fluint.Layer.Editor.Tools;

/// <summary>
///     An editing tool. There is one instance of each tool for the whole editor, shared by every viewport, so a
///     tool keeps nothing about a particular viewport in its own fields: that state lives on the viewport
///     (<c>context.AddState</c> in <see cref="Activate" />, <c>context.RemoveState</c> in <see cref="Deactivate" />).
///     <para>
///         Tools do not subscribe to anything. The viewport's <see cref="IToolManager" /> calls
///         <see cref="IInputLayer.Tick" /> on the active tool only, so a tool that is not active cannot react to
///         input by accident.
///     </para>
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface ITool : IModule, IInputLayer
{
    /// <summary>
    ///     An always-on tool is not offered in the toolbox and is never "the active tool". It is activated once
    ///     per viewport and ticks every frame, after the active tool. Camera navigation and global shortcuts are
    ///     always-on.
    /// </summary>
    bool AlwaysOn => false;

    /// <summary>The tool starts receiving ticks for this viewport. Create its per-viewport state here.</summary>
    void Activate(IViewportContext context);

    /// <summary>
    ///     The tool stops receiving ticks for this viewport. Abandon anything half-done and remove what
    ///     <see cref="Activate" /> created.
    /// </summary>
    void Deactivate(IViewportContext context);
}
