//
// MapCamera.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Levels.Commands;

[Command("map-camera", "Reads or sets the camera of one view of the map editor on the screen, in metres.", Access = CommandAccess.Write)]
public sealed class MapCamera(LevelWorkspace? workspace = null) : MapCommand<MapCamera.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var view = ViewOf(FindView(arguments.View));
        var camera = view.Camera;
        var target = Vector("target", arguments.Target);
        var position = Vector("position", arguments.Position);
        if (view.IsFlat)
        {
            if (position != null)
            {
                throw new LevelEditException("invalid_camera", "The flat views have no camera position.", "Use target for the middle of the view.");
            }

            // Metres for the width, because "metres per point" depends on how large the window happens to be.
            camera = new LevelCamera(target ?? camera.Target, target ?? camera.Target,
                arguments.Width is { } width ? width / view.Size.X : camera.Zoom);
        }
        else
        {
            if (arguments.Width != null)
            {
                throw new LevelEditException("invalid_camera", "The 3D view has no width.", "Move its position closer or further away.");
            }

            camera = camera with { Position = position ?? camera.Position, Target = target ?? camera.Target };
        }

        // The view brings numbers into the range it can show.
        camera = view.With(camera).Camera;
        Person.Cameras[view.Id] = camera;
        var direction = LevelViews.NameOf(view.Direction);
        return Answer(new { View = view.Id, Direction = direction, camera.Position, camera.Target, Width = view.IsFlat ? camera.Zoom * view.Size.X : (float?)null },
            view.IsFlat ? $"View {view.Id} ({direction}) shows {camera.Zoom * view.Size.X:0.##} m around {camera.Target}."
                : $"The camera of view {view.Id} (3D) is at {camera.Position} and looks at {camera.Target}.");
    }

    public sealed class Arguments
    {
        [Parameter(ViewHelp)]
        public string View
        {
            get;
            init;
        } = "3d";

        [Parameter("The point in the middle of the view: x y z.")]
        public float[]? Target
        {
            get;
            init;
        }

        [Parameter("Where the 3D camera is: x y z.")]
        public float[]? Position
        {
            get;
            init;
        }

        [Parameter("How many metres a flat view shows from left to right.", Minimum = 0.1, Maximum = 5000)]
        public float? Width
        {
            get;
            init;
        }
    }
}
