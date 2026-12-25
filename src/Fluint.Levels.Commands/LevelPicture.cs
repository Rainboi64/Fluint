//
// LevelPicture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

[Command("level-picture", "Draws the current level into a PNG file in the folder \"pictures\" of the project and returns it. " +
                          "top, bottom, front (seen from the south), back, left (seen from the west, z to the right) and right are drawings with a grid, " +
                          "coordinates in metres and names; perspective is shaded 3D. They look the same whatever look the views of a person have; " +
                          "for their finished picture with light and shadows use map-screenshot.",
    Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class LevelPicture(LevelWorkspace? workspace = null, ILevelViewRenderer? renderer = null,
    ILevelEditor? editor = null, IVirtualFileSystem? project = null, IPrefabs? prefabs = null,
    IMaterialImages? images = null, IMainThreadDispatcher? dispatcher = null, IMaterialScripts? scripts = null) : LevelCommand<LevelPicture.Arguments>(workspace, prefabs, dispatcher)
{
    protected override bool IsSlow => true;

    protected override CommandResult Execute(Arguments arguments)
    {
        LoadImages(images, scripts);
        // What runs is only in the level itself, where it changes all the time. A level at rest is drawn from a copy, and the window goes on.
        var (level, focus) = OnMain(() => (Level.Motion.State == MotionState.Stopped ? Level.CopyToRead() : null, FocusOf(arguments)));
        return level != null ? Draw(level, focus, arguments) : OnMain(() => Draw(Level, focus, arguments));
    }

    private LevelBounds? FocusOf(Arguments arguments)
    {
        LevelBounds? focus = null;
        var chosen = arguments.Focus.Length == 0 ? [] : Need(editor).Find(Session, arguments.Focus);
        PointAt(chosen);
        foreach (var entity in chosen)
        {
            focus = LevelBounds.Union(focus, Level.BoundsOf(entity));
        }

        return focus;
    }

    private CommandResult Draw(LevelDocument level, LevelBounds? focus, Arguments arguments)
    {
        var name = string.IsNullOrEmpty(arguments.File) ? $"{arguments.View.ToString().ToLowerInvariant()}.png" : arguments.File;
        var path = "pictures/" + WithEnding(name, ".png", "plan.png");
        Need(project).Find(path); // Refuses a bad name before the work is done.
        var image = Need(renderer).Render(level, new LevelViewOptions
        {
            View = arguments.View,
            Width = arguments.Width,
            Height = arguments.Height,
            Labels = arguments.Labels,
            Section = arguments.Section,
            Focus = focus,
            CameraPosition = Vector("camera", arguments.Camera),
            CameraTarget = Vector("target", arguments.Target)
        });
        // Pictures are for looking at once, so the previous one of the same name is replaced without asking.
        var png = Need(renderer).ToPng(image);
        project!.Write(path, png);
        List<string> notes = [.. image.Notes, .. level.Growths.Unfinished.Select(name => $"{name} is still growing, so the picture shows an older form of it, or a part. Ask again in a moment.")];
        return Answer(new { File = path, FullPath = FullPath(path), image.Width, image.Height, Notes = notes },
            string.Join('\n', [$"Drew {FullPath(path)}.", .. notes]), new CommandImage(png));
    }

    public sealed class Arguments
    {
        [Parameter("Which view.")]
        public LevelView View
        {
            get;
            init;
        } = LevelView.Perspective;

        [Parameter("Names or ids of the objects to fill the picture with. Everything when left out.")]
        public string[] Focus
        {
            get;
            init;
        } = [];

        [Parameter("Cuts the level open: hides what is above this height (top), below it (bottom), or on the side of the viewer of this z (front, back) or x (left, right), in metres. Use 1.5 with top for a floor plan.")]
        public float? Section
        {
            get;
            init;
        }

        [Parameter("Where the 3D camera is: x y z in metres. Chosen automatically when left out.")]
        public float[]? Camera
        {
            get;
            init;
        }

        [Parameter("The point the 3D camera looks at: x y z in metres.")]
        public float[]? Target
        {
            get;
            init;
        }

        [Parameter("Which names to write: none, those of groups and single objects (outermost), or all.")]
        public LevelLabels Labels
        {
            get;
            init;
        } = LevelLabels.Outermost;

        [Parameter("Width in pixels.", Minimum = 64, Maximum = 4096)]
        public int Width
        {
            get;
            init;
        } = 1024;

        [Parameter("Height in pixels.", Minimum = 64, Maximum = 4096)]
        public int Height
        {
            get;
            init;
        } = 1024;

        [Parameter("File name ending in .png. The name of the view when left out.")]
        public string? File
        {
            get;
            init;
        }
    }
}
