//
// SampleLevelTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The whole way: a script becomes a level, pictures, a project file and exports.</summary>
public class SampleLevelTests
{
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "sample-output");

    [Fact]
    public void TheSampleIsBuiltDrawnSavedAndExported()
    {
        Directory.CreateDirectory(Output);
        using var level = new Level(new TestHost(workspace: new LevelWorkspace(Output)));
        level.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")));

        var description = level.Host.Queries.Describe(level.Document);
        File.WriteAllText(Path.Combine(Output, "description.json"), LevelJson.Serialize(description));
        Assert.Empty(description.ObjectsWithProblems);

        foreach (var (name, options) in new (string, LevelViewOptions)[]
                 {
                     ("top", new LevelViewOptions { View = LevelView.Top }),
                     ("plan", new LevelViewOptions { View = LevelView.Top, Section = 1.2f }),
                     ("front", new LevelViewOptions { View = LevelView.Front }),
                     ("front-section", new LevelViewOptions { View = LevelView.Front, Section = 4 }),
                     ("side", new LevelViewOptions { View = LevelView.Side }),
                     ("side-section", new LevelViewOptions { View = LevelView.Side, Section = 12.1f }),
                     ("perspective", new LevelViewOptions()),
                     ("perspective-open", new LevelViewOptions { Section = 2.5f }),
                     ("perspective-inside", new LevelViewOptions { CameraPosition = new(1, 1.7f, 7), CameraTarget = new(8, 1.2f, 4), FieldOfView = 70 })
                 })
        {
            var image = level.Host.Renderer.Render(level.Document, options);
            File.WriteAllBytes(Path.Combine(Output, name + ".png"), level.Host.Renderer.ToPng(image));
            File.WriteAllLines(Path.Combine(Output, name + ".txt"), image.Notes);
            Assert.Equal(image.Pixels, level.Host.Renderer.Render(level.Document, options).Pixels);
        }

        level.Host.Documents.Save(level.Document, "two-rooms.level", true);
        Assert.False(level.Document.IsModified);

        using var other = new TestHost(workspace: new LevelWorkspace(Output));
        var loaded = other.Documents.Open("two-rooms.level");
        Assert.Equal(level.State(), Level.State(loaded));

        foreach (var format in new[] { "glb", "gltf", "obj" })
        {
            foreach (var file in other.Export.Export(loaded, format, new LevelExportOptions { Name = "two-rooms" }).Files)
            {
                File.WriteAllBytes(Path.Combine(Output, file.Name), file.Content);
            }
        }
    }
}
