//
// ILevelPicture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>Draws a level on the graphics card, the same way as a view of the editor, for a program that has no editor around it.</summary>
/// <remarks>Whoever asks for one owns it. It can draw several views, told apart by <see cref="MapView.Id" />. Everything here belongs to the main thread.</remarks>
[Initialization(InitializationMethod.Transient)]
public interface ILevelPicture : IModule, IDisposable
{
    /// <summary>The level as it is now. A picture in which nothing has changed is not drawn again.</summary>
    /// <param name="level">What to draw.</param>
    /// <param name="view">From where.</param>
    /// <param name="scale">Pixels per point.</param>
    /// <param name="look">The name of an <see cref="IViewLook" />.</param>
    /// <returns>It belongs to this object and can be another one the next time.</returns>
    TextureView Draw(LevelDocument level, MapView view, Vector2 scale, string look = ViewLooks.Materials);
}
