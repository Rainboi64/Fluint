// 
// IUILayer.cs
// 
// Copyright (C) 2023 Yaman Alhalabi

using System.Collections.Generic;

namespace Fluint.Layer.UI;

[Initialization(InitializationMethod.Scoped)]
public interface IUILayer : IModule
{
    public IDictionary<string, IGuiComponent> Controls
    {
        get;
    }

    void Render();
    void Load();
}