//
// IModalOperation.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using Fluint.Layer.Editor.Viewport;

namespace Fluint.Layer.Editor.Tools;

/// <summary>
///     An operation that, once started, owns all of a viewport's input until it ends: a grab/rotate/scale
///     session that follows the mouse until you confirm or cancel, or fly navigation while a key is held.
///     <para>
///         "Modal" means the same keys and clicks mean something different while it runs (X picks an axis
///         instead of doing whatever X normally does), so nothing else may see them. A viewport runs at most one
///         modal operation at a time; start one with <see cref="IToolManager.TryBeginModal" />.
///     </para>
/// </summary>
public interface IModalOperation
{
    /// <summary>Advances the operation by one frame.</summary>
    /// <returns><c>true</c> while it is still running, <c>false</c> once it has confirmed or cancelled itself.</returns>
    bool Tick(IViewportContext context, InputFrame input);

    /// <summary>
    ///     Called when the tool manager has to end the operation early (the active tool changed). Undo whatever
    ///     the operation has changed so far.
    /// </summary>
    void Cancel(IViewportContext context);
}
