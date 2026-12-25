//
// TurningBlock.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Windowing;

namespace Fluint.Browser;

/// <summary>One block, made with an operation of the level editor, drawn as in the editor, and turned a little in every frame.</summary>
internal sealed class TurningBlock(IGraphicsFactory factory, ILevelPicture picture, ILevelDocuments documents, ILevelEditor editor) : IPuppet
{
    private const float DegreesPerSecond = 40;

    private readonly long _began = Stopwatch.GetTimestamp();
    private readonly string _look = Page.Look() is { Length: > 0 } look ? look : ViewLooks.Materials;
    private LevelDocument? _level;
    private Entity _block;
    private PictureOnScreen? _screen;
    private IWindow? _window;
    private int _frames;

    public void SetPossessed(IWindow possessor)
    {
        _window = possessor;
    }

    public void OnLoad()
    {
        _level = documents.Create();
        var made = editor.ExecuteJson(_level.OpenSession("page"), File.ReadAllText("/project/block.json"));
        if (!made.Ok)
        {
            throw new InvalidOperationException($"{made.Error?.Message} {made.Error?.Hint}");
        }

        _block = _level.FindByName("block").Single();
        _screen = new PictureOnScreen(factory);
    }

    public void PreRender(double delay)
    {
        var seconds = (float)Stopwatch.GetElapsedTime(_began).TotalSeconds;
        var pose = _level!.Registry.Get<Pose>(_block);
        _level.Registry.Set(_block, pose with { Rotation = Pose.About(LevelAxis.Y, seconds * DegreesPerSecond % 360) });

        var size = new Vector2(_window!.Size.X, _window.Size.Y);
        var view = new MapView(LevelView.Perspective, new LevelCamera(new Vector3(2.6f, 2.5f, 3.4f), new Vector3(0, 0.75f, 0), 40), size, "page");
        _screen!.Show(picture.Draw(_level, view, _window.ScaleRate, _look), size * _window.ScaleRate);
        if (++_frames is 1)
        {
            Page.FirstPicture();
        }
    }
}
