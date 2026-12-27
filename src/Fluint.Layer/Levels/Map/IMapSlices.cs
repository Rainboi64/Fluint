//
// IMapSlices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels.Map;

/// <summary>What the <see cref="IWheel" /> offers over a view of the level. Every class that implements this is found by the module scan.</summary>
/// <remarks>
///     <para>
///         Those of the editor itself come first, then those of modules in the order of their class names. A place that is taken stays with the one
///         that has it. A module with more than one thing puts them behind one slice, see <see cref="WheelSlice.Behind" />, which can also be a slice of somebody else.
///     </para>
///     <para>What a tool has on the wheel while it is in the hand, it says itself: <see cref="IMapTool.WheelOf" />.</para>
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IMapSlices : IModule
{
    /// <summary>What fits now. Called often while the wheel is open, so it is quick and changes nothing.</summary>
    /// <param name="context"><see cref="IMapContext.View" /> is the view that the wheel is over.</param>
    /// <param name="kind">What the wheel is for.</param>
    IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheelKind kind);
}

/// <summary>What the wheel over a view of the level is for. The first that fits is taken, in this order.</summary>
public enum MapWheelKind
{
    /// <summary>A tool is in the hand and has something to offer: <see cref="MapState.Tool" />.</summary>
    Tool,

    /// <summary>The corners, edges or faces of the block that is edited.</summary>
    Elements,

    /// <summary>Something is selected.</summary>
    Objects,

    /// <summary>Nothing is selected.</summary>
    Nothing
}
