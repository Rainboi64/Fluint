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
    /// <summary>
    ///     For a module whose things are something of their own, such as a joint: what the middle of the wheel calls the selection, when that is one of them. The wheel is
    ///     then for that, and its <see cref="MapWheel.Owner" /> fills it. Null for everything else.
    /// </summary>
    string? TitleOf(IMapContext context) => null;

    /// <summary>What fits now. Called often while the wheel is open, so it is quick and changes nothing.</summary>
    /// <param name="context"><see cref="IMapContext.View" /> is the view that the wheel is over.</param>
    /// <param name="wheel">What the wheel is for.</param>
    IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheel wheel);
}

/// <summary>What the wheel over a view of the level is for. The first that fits is taken, in this order.</summary>
public enum MapWheelKind
{
    /// <summary>A tool is in the hand and has something to offer.</summary>
    Tool,

    /// <summary>The corners, edges or faces of the block that is edited.</summary>
    Elements,

    /// <summary>The level plays, or stands still in the middle of it.</summary>
    Playing,

    /// <summary>The selection is something that a module knows more about, see <see cref="IMapSlices.TitleOf" />.</summary>
    Own,

    /// <summary>Whatever else is selected.</summary>
    Objects,

    /// <summary>Nothing is selected.</summary>
    Nothing
}

/// <param name="Kind">What it is for.</param>
/// <param name="Tool">The id of the tool, when it is for one.</param>
/// <param name="Owner">Whose the selection is, when it is <see cref="MapWheelKind.Own" />.</param>
public sealed record MapWheel(MapWheelKind Kind, string? Tool = null, IMapSlices? Owner = null);
