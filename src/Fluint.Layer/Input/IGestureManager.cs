//
// IGestureManager.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Input;

/// <summary>The touchpad of one window.</summary>
[Initialization(InitializationMethod.Scoped)]
public interface IGestureManager : IModule
{
    /// <summary>What happened between the last two calls of <see cref="Update" />. The same for everybody in a frame.</summary>
    GestureSnapshot Snapshot { get; }
    void Load(IWindowProvider provider);

    /// <summary>For the window: called once at the start of every frame.</summary>
    void Update();
}
