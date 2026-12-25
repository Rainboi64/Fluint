//
// MapScreenshot.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;

namespace Fluint.Levels.Commands;

// On the caller's thread, because the picture is made by the next frame, and the main thread has to draw it.
[Command("map-screenshot", "A picture of the editor window as the person sees it, or of one view. It is returned and also kept in the folder \"pictures\" " +
                           "of the project. Give a view the look \"materials\" with map-look first, and its picture has only the level in it, without grid, " +
                           "handles and marks. For a drawing with a grid and coordinates of the level use level-picture.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class MapScreenshot(LevelWorkspace? workspace = null, IWindowCapture? capture = null, IMainThreadDispatcher? dispatcher = null,
    ILevelViewRenderer? renderer = null, IVirtualFileSystem? project = null) : MapCommand<MapScreenshot.Arguments>(workspace)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    protected override CommandResult Execute(Arguments arguments)
    {
        var name = string.IsNullOrEmpty(arguments.File) ? "window.png" : arguments.File;
        var path = "pictures/" + WithEnding(name, ".png", "window.png");
        Need(project).Find(path); // Refuses a bad name before the work is done.
        if (Need(dispatcher).IsMainThread)
        {
            throw new LevelEditException("cannot_wait", "The picture cannot be taken from the main thread, which would have to draw it.");
        }

        // First, so that a missing editor is an answer and not a long wait.
        var view = dispatcher!.Invoke(() => arguments.View is { } name ? FindView(name) : Map.IsOpen ? null : "");
        var taking = Need(capture).CaptureAsync();
        if (!taking.Wait(Patience))
        {
            throw new LevelEditException("no_frame", "The window did not draw anything for ten seconds.", "Is it minimised?");
        }

        var image = taking.Result;
        if (view != null)
        {
            var pane = dispatcher.Invoke(() => Map.Panes.TryGetValue(view, out var found) ? found : (MapPane?)null)
                       ?? throw new LevelEditException("not_shown", $"View {view} is not shown at the moment.", "Use map-layout or panel-open first.");
            image = Cut(image, pane);
        }

        var png = Need(renderer).ToPng(new LevelImage(image.Width, image.Height, image.Pixels, []));
        project!.Write(path, png);
        return Answer(new { File = path, FullPath = FullPath(path), image.Width, image.Height },
            $"Took {FullPath(path)}, {image.Width} x {image.Height}.", new CommandImage(png));
    }

    private static WindowImage Cut(WindowImage image, MapPane pane)
    {
        var left = Math.Clamp((int)(pane.Position.X * image.Scale.X), 0, image.Width - 1);
        var top = Math.Clamp((int)(pane.Position.Y * image.Scale.Y), 0, image.Height - 1);
        var width = Math.Clamp((int)(pane.Size.X * image.Scale.X), 1, image.Width - left);
        var height = Math.Clamp((int)(pane.Size.Y * image.Scale.Y), 1, image.Height - top);
        var pixels = new byte[width * height * 4];
        for (var row = 0; row < height; row++)
        {
            Array.Copy(image.Pixels, ((top + row) * image.Width + left) * 4, pixels, row * width * 4, width * 4);
        }

        return new WindowImage(width, height, pixels, image.Scale);
    }

    public sealed class Arguments
    {
        [Parameter("Only this view, the whole window when left out. " + ViewHelp)]
        public string? View
        {
            get;
            init;
        }

        [Parameter("File name ending in .png. It replaces an older picture of that name.")]
        public string? File
        {
            get;
            init;
        }
    }
}
