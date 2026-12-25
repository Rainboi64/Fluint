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
    public static readonly PanelIcon Play = new("play", []) { Areas = [[new Vector2(0.24f, 0.12f), new Vector2(0.88f, 0.5f), new Vector2(0.24f, 0.88f)]] };

    public static readonly PanelIcon Pause = new("pause", []) { Areas = [Box(0.2f, 0.14f, 0.42f, 0.86f), Box(0.58f, 0.14f, 0.8f, 0.86f)] };

    public static readonly PanelIcon Step = new("step", []) { Areas = [[new Vector2(0.14f, 0.14f), new Vector2(0.64f, 0.5f), new Vector2(0.14f, 0.86f)], Box(0.7f, 0.14f, 0.88f, 0.86f)] };

    public static readonly PanelIcon Stop = new("stop", []) { Areas = [Box(0.18f, 0.18f, 0.82f, 0.82f)] };

    /// <summary>Back to the beginning.</summary>
    public static readonly PanelIcon Restart = new("restart", []) { Areas = [[new Vector2(0.86f, 0.14f), new Vector2(0.36f, 0.5f), new Vector2(0.86f, 0.86f)], Box(0.12f, 0.14f, 0.3f, 0.86f)] };

    public static readonly PanelIcon Add = new("add", [[new Vector2(0.5f, 0.15f), new Vector2(0.5f, 0.85f)], [new Vector2(0.15f, 0.5f), new Vector2(0.85f, 0.5f)]]);

    /// <summary>A hill, and what pulls it up.</summary>
    public static readonly PanelIcon Sculpt = new("sculpt",
        [[new Vector2(0.06f, 0.88f), new Vector2(0.24f, 0.84f), new Vector2(0.38f, 0.66f), new Vector2(0.5f, 0.58f), new Vector2(0.62f, 0.66f), new Vector2(0.76f, 0.84f), new Vector2(0.94f, 0.88f)],
            [new Vector2(0.5f, 0.46f), new Vector2(0.5f, 0.1f)], [new Vector2(0.36f, 0.24f), new Vector2(0.5f, 0.1f), new Vector2(0.64f, 0.24f)]]);

    /// <summary>A box with a pin on each side.</summary>
    public static readonly PanelIcon Function = new("function",
        [[new Vector2(0.22f, 0.2f), new Vector2(0.78f, 0.2f), new Vector2(0.78f, 0.8f), new Vector2(0.22f, 0.8f), new Vector2(0.22f, 0.2f)], [new Vector2(0.04f, 0.5f), new Vector2(0.22f, 0.5f)], [new Vector2(0.78f, 0.5f), new Vector2(0.96f, 0.5f)]]);

    private static Vector2[] Box(float left, float top, float right, float bottom)
    {
        return [new Vector2(left, top), new Vector2(right, top), new Vector2(right, bottom), new Vector2(left, bottom)];
    }
}
