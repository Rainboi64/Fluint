//
// IObjectDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Ecs;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Shows more about a selected object in the panel "Details", for a module that brings components of its own. Every class that implements this is
///     found by the module scan.
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface IObjectDetails : IModule
{
    /// <summary>Whether it has something to show about an object. Asked for every picture.</summary>
    bool Knows(LevelDocument document, Entity entity);

    /// <summary>Shows it, below the name of the object. Changes go through <see cref="IMapContext.Execute" />, so that they can be undone.</summary>
    void Draw(IPanelUi ui, IMapContext context, Entity entity);
}
