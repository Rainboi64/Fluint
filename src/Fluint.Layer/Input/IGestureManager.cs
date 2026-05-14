//
// IGestureManager.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Input;

[Initialization(InitializationMethod.Scoped)]
public interface IGestureManager : IModule
{
    GestureSnapshot Snapshot { get; }
    void Load(IWindowProvider provider);
    void Update();
}
