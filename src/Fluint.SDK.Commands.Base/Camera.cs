//
// Camera.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Commands;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.API;

namespace Fluint.SDK.Commands.Base;

/// <summary>Finding a viewport's camera, shared by <see cref="Camera" /> and <see cref="CameraSet" />.</summary>
internal static class Cameras
{
    /// <returns>Null, with <paramref name="error" /> set, when there is no such viewport.</returns>
    public static ICamera Find(IViewportRegistry viewports, int? viewport, out int index, out CommandResult error)
    {
        index = -1;
        error = null;

        if (viewports is null || viewports.Viewports.Count == 0)
        {
            error = CommandResult.Error("There is no viewport: no camera view is open. In the editor, open one with Tools > Camera.");
            return null;
        }

        if (viewport is { } wanted)
        {
            if (wanted < 0 || wanted >= viewports.Viewports.Count)
            {
                error = CommandResult.Error(
                    $"There is no viewport {wanted}. The viewports are numbered 0 to {viewports.Viewports.Count - 1}.");
                return null;
            }

            index = wanted;
        }
        else
        {
            // The viewport the user last worked in, or the first one.
            var current = viewports.Current;
            index = 0;

            for (var candidate = 0; candidate < viewports.Viewports.Count; candidate++)
            {
                if (ReferenceEquals(viewports.Viewports[candidate], current))
                {
                    index = candidate;
                }
            }
        }

        return viewports.Viewports[index].Camera;
    }

    public static CommandResult Describe(ICamera camera, int viewport)
    {
        var position = camera.Position;

        return CommandResult.Ok(new
        {
            viewport,
            position = new[] { position.X, position.Y, position.Z },
            pitch = camera.Pitch,
            yaw = camera.Yaw,
            zoom = camera.Zoom,
            fov = camera.Fov,
            projection = CommandNaming.ToSnakeCase(camera.ProjectionMode.ToString()),
            front = new[] { camera.Front.X, camera.Front.Y, camera.Front.Z },
            up = new[] { camera.Up.X, camera.Up.Y, camera.Up.Z }
        }, string.Create(CultureInfo.InvariantCulture,
            $"Viewport {viewport}: position ({position.X:0.###}, {position.Y:0.###}, {position.Z:0.###}), " +
            $"pitch {camera.Pitch:0.###}, yaw {camera.Yaw:0.###}, zoom {camera.Zoom:0.####}, fov {camera.Fov:0.#}, " +
            $"{camera.ProjectionMode}"));
    }
}

[Command("camera", "Reports where a viewport's camera is and where it looks: position, pitch, yaw, zoom, field " +
                   "of view and projection.",
    Access = CommandAccess.Read)]
public class Camera : Command<Camera.Arguments>
{
    private readonly IViewportRegistry _viewports;

    // Optional: the console-only host has no viewports, and may not have the module that registers them.
    public Camera(IViewportRegistry viewports = null)
    {
        _viewports = viewports;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var camera = Cameras.Find(_viewports, arguments.Viewport, out var viewport, out var error);
        return camera is null ? error : Cameras.Describe(camera, viewport);
    }

    public sealed class Arguments
    {
        [Parameter("Number of the viewport, starting at 0. Left out: the one last used.", Minimum = 0)]
        public int? Viewport
        {
            get;
            init;
        }
    }
}

// Write, not Read: the view the user is looking at changes. Only the values that are given change.
[Command("camera-set", "Moves or turns a viewport's camera. Give only the values to change; the rest stay as " +
                       "they are. Returns the camera as it is afterwards.",
    Access = CommandAccess.Write)]
public class CameraSet : Command<CameraSet.Arguments>
{
    private readonly IViewportRegistry _viewports;

    public CameraSet(IViewportRegistry viewports = null)
    {
        _viewports = viewports;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var camera = Cameras.Find(_viewports, arguments.Viewport, out var viewport, out var error);

        if (camera is null)
        {
            return error;
        }

        var position = camera.Position;
        position.X = arguments.X ?? position.X;
        position.Y = arguments.Y ?? position.Y;
        position.Z = arguments.Z ?? position.Z;
        camera.Position = position;

        camera.Pitch = arguments.Pitch ?? camera.Pitch;
        camera.Yaw = arguments.Yaw ?? camera.Yaw;
        camera.Zoom = arguments.Zoom ?? camera.Zoom;
        camera.Fov = arguments.Fov ?? camera.Fov;
        camera.ProjectionMode = arguments.Projection ?? camera.ProjectionMode;

        // Front, up and right are derived from pitch and yaw.
        camera.UpdateVectors();

        return Cameras.Describe(camera, viewport);
    }

    // Every property is nullable: "not given" has to be different from 0, which is a perfectly good position.
    public sealed class Arguments
    {
        [Parameter("New position on the X axis.")]
        public float? X
        {
            get;
            init;
        }

        [Parameter("New position on the Y axis.")]
        public float? Y
        {
            get;
            init;
        }

        [Parameter("New position on the Z axis.")]
        public float? Z
        {
            get;
            init;
        }

        [Parameter("Looking up or down, in the unit the 'camera' command reports.")]
        public float? Pitch
        {
            get;
            init;
        }

        [Parameter("Looking left or right, in the unit the 'camera' command reports.")]
        public float? Yaw
        {
            get;
            init;
        }

        [Parameter("Zoom factor (used by the orthogonal projection).", Minimum = 0)]
        public float? Zoom
        {
            get;
            init;
        }

        [Parameter("Field of view in degrees (used by the perspective projection).", Minimum = 1, Maximum = 179)]
        public float? Fov
        {
            get;
            init;
        }

        [Parameter("The kind of projection.")]
        public ProjectionMode? Projection
        {
            get;
            init;
        }

        [Parameter("Number of the viewport, starting at 0. Left out: the one last used.", Minimum = 0)]
        public int? Viewport
        {
            get;
            init;
        }
    }
}
