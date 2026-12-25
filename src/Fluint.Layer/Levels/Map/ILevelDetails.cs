//
// ILevelDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Shows more about the whole level in the panel "Details" while nothing is selected, for a module that brings something of its own that belongs to a level.
///     Every class that implements this is found by the module scan.
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface ILevelDetails : IModule
{
    /// <summary>Whether it has something to show about a level. Asked for every picture.</summary>
    bool Knows(LevelDocument document);

    /// <summary>Shows it, below the size of the level. Changes go through <see cref="IMapContext.Execute" />, so that they can be undone.</summary>
    void Draw(IPanelUi ui, IMapContext context);
}
