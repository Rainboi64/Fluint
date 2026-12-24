//
// WritingTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>What it costs to show a level-edit while it is written, and what a level-check costs the main thread.</summary>
internal static class WritingTimes
{
    private const float Scale = 2;
    private static readonly MapView View = new(LevelView.Perspective, new LevelCamera(new Vector3(25, 30, 45), new Vector3(-30, 30, 0), 0.02f), new Vector2(1600, 900));

    public static void Run(string backend, int pieces, int operations, int frames)
    {
        using var lab = new Lab(backend);
        Scenes.Blocks(lab.Document, pieces);
        lab.Workspace.Documents.Add(lab.Document);
        lab.Workspace.Current = lab.Document;
        var map = new MapController(lab.Workspace, lab.Get<ILevelEditor>(), lab.Get<ILevelDocuments>(), lab.Get<ISolidTriangulator>(), () => [], prefabs: lab.Get<IPrefabs>());
        var preview = lab.Packet.GetInstances<ICommandPreview>().Single(each => each.Command == "level-edit");
        Console.WriteLine($"{backend}, {pieces:#,0} blocks, {operations} operations"
#if DEBUG
                          + ", debug build"
#endif
        );

        Time("a copy of the level", 10, _ => lab.Document.CopyToRead());
        var checker = lab.Get<ILevelChecker>();
        if (pieces <= 5000)
        {
            Time("level-check", 1, _ => checker.Check(lab.Document)); // Minutes with more.
        }

        var draft = new CommandDraft(CommandCaller.Agent("speed", "1"), "level-edit");
        draft.Input.Write("{\"operations\":[");
        for (var i = 0; i < 20; i++)
        {
            Frame();
        }

        Time("a frame, nobody writes", frames, _ => Frame());
        Write(0);
        Time("a frame, the first operation", 1, _ => Frame(true));
        Time("a frame, one more each time", operations - 1, i => Frame(Write(i + 1)));
        Time($"a frame, {map.Drafts.Ghosts.Count} are shown", frames, _ => Frame());
        preview.End(draft);
        Time("a frame, the call has come", 1, _ => Frame());
        draft = new CommandDraft(draft.Caller, draft.Command);
        draft.Input.Write("{\"operations\":[");
        Write(0);
        Time("a frame, first of another call", 1, _ => Frame(true));

        bool Write(int i)
        {
            draft.Input.Write(string.Create(CultureInfo.InvariantCulture, $$"""{"op":"create_box","min":[{{i % 10 * 2}},4,{{i / 10 * 2}}],"max":[{{i % 10 * 2 + 1}},6,{{i / 10 * 2 + 1}}]},"""));
            return true;
        }

        void Frame(bool isWriting = false)
        {
            if (isWriting)
            {
                preview.Show(draft);
            }

            map.Scene.Update(map.Document);
            map.Others.Update(LevelWork.Now, 0.016);
            map.Drafts.Update(map.Others.All);
            lab.Renderer.Update(map.Scene, new Palette(new Layer.UI.ThemeValues()), [], [], default);
            lab.Renderer.Show(map.Drafts.Ghosts, map.Drafts.Version);
            lab.Renderer.Draw(View, new Vector2(Scale, Scale), 1, Layer.Levels.Looks.ViewLooks.Materials);
            lab.Finish();
        }
    }

    private static void Time(string name, int count, Action<int> frame)
    {
        var times = new double[count];
        for (var i = 0; i < count; i++)
        {
            var clock = Stopwatch.StartNew();
            frame(i);
            times[i] = clock.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        Console.WriteLine($"  {name,-32} {times[count / 2],9:0.00} ms, slowest {times[^1]:0.00}");
    }
}
