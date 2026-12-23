//
// ClassicEditorScreen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;

namespace Fluint.Editor.Layout;

/// <summary>The original editor, <see cref="MainWindowLayout" />, as a screen the host can choose.</summary>
public sealed class ClassicEditorScreen(ModulePacket packet) : IEditorScreen
{
    public string Name => "classic";

    public string Description => "The original editor for meshes and sketches.";

    public void Open(IWindow window)
    {
        new MainWindowLayout(packet).Initialize(window.UILayer);
    }
}
