//
// Landing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Walking;

/// <summary>Where somebody begins to walk who has looked at the level from above: at what they looked at, and not after a long fall.</summary>
internal static class Landing
{
    // From lower than this one just stands up or jumps down, in metres.
    private const float High = 4;

    /// <summary>Moves the camera there, looking the same way but level. It stays when it is not high up or nothing is in the picture.</summary>
    public static void Land(MapController map, MapView view)
    {
        // The middle of the picture may show the sky, but then there is mostly something below that.
        for (var down = 0.5f; down < 1; down += 0.1f)
        {
            if (ScenePicker.Seen(map.Scene, view, view.Size * new Vector2(0.5f, down)) is not { } hit)
            {
                continue;
            }

            if (view.Camera.Position.Y - hit.Point.Y > High)
            {
                var eyes = hit.Point + new Vector3(0, map.State.Walker.Eyes, 0);
                var ahead = new Vector3(view.Forward.X, 0, view.Forward.Z);
                map.Session.Cameras[view.Id] = view.Camera with { Position = eyes, Target = eyes + (ahead.Length() < 1e-3f ? -Vector3.UnitZ : Vector3.Normalize(ahead)) };
            }

            return;
        }
    }
}
