//
// WalkTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Editor.Map.Tools;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times what the map editor does in a frame before anything is drawn, while somebody walks through a large level.</summary>
internal static class WalkTimes
{
    private static readonly Vector2 Size = new(1600, 900);

    public static void Run(string backend, int pieces, int frames)
    {
        foreach (var scene in new[] { "forest", "copies", "blocks" })
        {
            using var lab = new Lab(backend);
            switch (scene)
            {
                case "forest": Scenes.Forest(lab.Document, pieces, 1000, 8); break;
                case "copies": Scenes.Copies(lab.Document, pieces / 7, 8); break;
                default: Scenes.Blocks(lab.Document, pieces / 10); break;
            }

            Console.WriteLine($"{scene}, {(scene == "blocks" ? pieces / 10 : pieces):#,0} pieces, without drawing"
#if DEBUG
                              + ", debug build"
#endif
            );
            lab.Workspace.Current = lab.Document;
            var map = new MapController(lab.Workspace, lab.Get<ILevelEditor>(), lab.Get<ILevelDocuments>(), lab.Get<ISolidTriangulator>(), () => [new SelectTool()]);
            var input = new ScriptedInput();
            var view = map.State.FindView(LevelViews.NameOf(LevelView.Perspective))!;
            map.State.Panes[view] = new MapPane(Vector2.Zero, Size);
            input.MouseLocation = Size / 2;
            map.Session.Cameras[view] = new LevelCamera(new Vector3(0.7f, 6, 0.9f), new Vector3(1.7f, 5.9f, 1.4f), 60) { View = LevelView.Perspective };
            do
            {
                Frame();
                Thread.Sleep(1);
            } while (map.Scene.IsWaiting);

            if (map.Document != lab.Document || map.Scene.Objects.Count() != lab.Document.Objects().Count)
            {
                throw new InvalidOperationException("The map editor shows another level.");
            }

            Time("nothing", _ => { });
            Time("the mouse moves", Look);
            map.State.Walks[view] = MapWalk.Flying;
            Time("flying, standing still", _ => { });
            input.Press(Key.W);
            Time("flying", Look);
            input.Release(Key.W);
            map.State.Walks[view] = MapWalk.OnFoot;
            Time("on foot, standing still", _ => { });
            input.Press(Key.W);
            Time("on foot", Look);
            var thing = lab.Document.Objects()[lab.Document.Objects().Count / 2];
            var pose = lab.Document.PoseOf(thing);
            Time("on foot, something moves", i =>
            {
                Look(i);
                lab.Document.Registry.Set(thing, pose with { Position = pose.Position + new Vector3(i % 20 * 0.1f, 0, 0) });
            });
            if (map.State.Walks[view] != MapWalk.OnFoot)
            {
                Console.WriteLine($"  It was not on foot: {map.Message.Text}");
            }

            map.Close();

            void Look(int i)
            {
                input.Move(new Vector2(i / 40 % 2 == 0 ? 3 : -3, 0));
            }

            void Frame()
            {
                map.Update(input, 1 / 60.0, view, true, default);
                input.NextFrame();
            }

            void Time(string name, Action<int> before)
            {
                var times = new List<double>();
                for (var i = 0; i < frames * 2; i++)
                {
                    before(i);
                    var clock = Stopwatch.StartNew();
                    Frame();
                    if (i >= frames)
                    {
                        times.Add(clock.Elapsed.TotalMilliseconds); // Before that .NET still improves the code.
                    }
                }

                times.Sort();
                Console.WriteLine($"  {name,-26} {times[times.Count / 2],8:0.000} ms, the slowest {times[^1],8:0.000} ms");
            }
        }
    }
}
