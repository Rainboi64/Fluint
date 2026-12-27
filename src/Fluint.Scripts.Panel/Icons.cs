//
// Icons.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>What is on the buttons of the bar.</summary>
internal static class Icons
{
    /// <summary>A box with a pin on each side.</summary>
    public static readonly PanelIcon Function = new("function",
        [[new Vector2(0.22f, 0.2f), new Vector2(0.78f, 0.2f), new Vector2(0.78f, 0.8f), new Vector2(0.22f, 0.8f), new Vector2(0.22f, 0.2f)], [new Vector2(0.04f, 0.5f), new Vector2(0.22f, 0.5f)], [new Vector2(0.78f, 0.5f), new Vector2(0.96f, 0.5f)]]);

}
