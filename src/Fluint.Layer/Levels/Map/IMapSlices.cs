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
///     Those of the editor itself come first, then those of modules in the order of their class names. A place that is taken stays with the one
///     that has it. A module with more than one thing gives them a <see cref="WheelPage" /> of their own.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IMapSlices : IModule
{
    /// <summary>What fits to what is selected now. Called often while the wheel is open, so it is quick and changes nothing.</summary>
    /// <param name="context"><see cref="IMapContext.View" /> is the view that the wheel is over.</param>
    IReadOnlyList<WheelSlice> Of(IMapContext context);
}
