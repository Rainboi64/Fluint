//
// MaterialPicture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

[Command("material-picture", "Draws a material on a floor and a block, each two metres wide, into a PNG file in the folder \"pictures\" of the project and returns it. No level is needed, and none changes. " +
                             "It shows the colours; light, bumps and mirroring are only in map-screenshot.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class MaterialPicture(LevelWorkspace? workspace = null, IMaterials? materials = null, ILevelDocuments? documents = null, ILevelEditor? editor = null, ILevelViewRenderer? renderer = null,
    IVirtualFileSystem? project = null) : MaterialCommand<MaterialPicture.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        // A level of its own that nobody sees, so any thread can draw it.
        var level = Need(documents).Create();
        var session = level.OpenSession("picture", LevelUserKind.Agent);
        var name = LevelJson.Serialize(arguments.Name);
        var made = Need(editor).ExecuteJson(session, $$"""
            [{"op":"create_box","name":"floor","min":[-1.5,-0.1,-1.5],"max":[1.5,0,1.5],"material":{{name}}},
             {"op":"create_box","name":"block","min":[-0.7,0,-0.7],"max":[0.7,1.4,0.7],"material":{{name}}}]
            """);
        if (!made.Ok)
        {
            return Failed(made.Error!);
        }

        var path = "pictures/" + WithEnding(string.IsNullOrEmpty(arguments.File) ? $"{arguments.Name.Replace('/', '-')}.png" : arguments.File, ".png", "material.png");
        Need(project).Find(path); // Refuses a bad name before the work is done.
        var image = Need(renderer).Render(level, new LevelViewOptions
        {
            View = LevelView.Perspective, Width = arguments.Size, Height = arguments.Size, Labels = LevelLabels.None, CameraPosition = new Vector3(2.6f, 2.4f, 3.4f), CameraTarget = new Vector3(0, 0.45f, 0)
        });
        var png = Need(renderer).ToPng(image);
        project!.Write(path, png);
        return Answer(new { File = path, FullPath = FullPath(path), image.Width, image.Height, image.Notes }, string.Join('\n', [$"Drew {FullPath(path)}.", .. image.Notes]), new CommandImage(png));
    }

    public sealed class Arguments
    {
        [Parameter("The name as faces use it, such as \"wood\" or \"roof/tiles\".")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("Width and height in pixels.", Minimum = 64, Maximum = 2048)]
        public int Size
        {
            get;
            init;
        } = 512;

        [Parameter("File name ending in .png. The name of the material when left out.")]
        public string? File
        {
            get;
            init;
        }
    }
}
