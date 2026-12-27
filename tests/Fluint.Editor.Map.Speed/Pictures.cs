//
// Pictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Scene;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>The same pictures every time, to see whether a change makes something look different.</summary>
internal static class Pictures
{
    private static readonly Vector2 Size = new(800, 500);

    public static void Take(Lab lab, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "samples", "materials"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(lab.Workspace.ProjectFolder, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "samples", "materials"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }

        New();
        lab.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "levels", "two-rooms.json")));
        Shoot("house", new Vector3(-6, 9, 16), new Vector3(8, 0, 3));
        Shoot("house-inside", new Vector3(1, 1.7f, 7), new Vector3(7, 1.4f, 2));

        New();
        lab.Do("""
               [{"op":"create_ground","name":"land","size":[40,40],"material":"grass"},
                {"op":"shape_ground","ground":"land","how":"raise","points":[[-6,0,-4],[2,0,-8]],"size":10,"strength":3},
                {"op":"shape_ground","ground":"land","how":"lower","points":[[6,0,4]],"size":8,"strength":2},
                {"op":"create_box","name":"block","min":[2,0,3],"max":[3,1,4],"material":"stone"}]
               """);
        var (eye, at) = (new Vector3(9, 9, 20), new Vector3(0, 0.5f, 0));
        Shoot("ground", eye, at);
        Shoot("ground-selected", eye, at, [lab.Id("land")]);

        New();
        lab.Do("""
               [{"op":"create_box","name":"base","min":[-1,0,-1],"max":[1,0.3,1],"material":"brick"},
                {"op":"create_box","name":"turned","min":[-0.4,0.3,-0.4],"max":[0.4,1.8,0.4],"material":"planks"},
                {"op":"rotate","objects":["turned"],"axis":"y","degrees":30},
                {"op":"rotate","objects":["turned"],"axis":"z","degrees":20},
                {"op":"create_cylinder","name":"round","min":[-0.9,0.3,-0.9],"max":[-0.5,2.2,-0.5],"sides":12,"material":"brick"},
                {"op":"create_box","name":"plain","min":[0.4,0.3,0.5],"max":[0.9,1.1,0.9],"material":"marble"},
                {"op":"create_box","name":"lying","min":[-0.5,2,-0.5],"max":[1.2,2.2,0.5],"material":"brick"},
                {"op":"set_uv","objects":["lying"],"faces":"up","scale":[0.5,2],"rotation":30},
                {"op":"create_entity","name":"lamp","class":"light","position":[0,2.6,0]},
                {"op":"make_prefab","objects":["base","turned","round","plain","lying","lamp"],"prefab":"thing","name":"thing"},
                {"op":"place_copy","prefab":"thing","name":"second","position":[4,0,0],"rotation":[0,35,0]},
                {"op":"place_copy","prefab":"thing","name":"tilted","position":[-4,0.5,0],"rotation":[20,10,15]},
                {"op":"place_copy","prefab":"thing","name":"mirrored","position":[0,0,-4],"size":[-1,1,1]},
                {"op":"place_copy","prefab":"thing","name":"stretched","position":[5,0,-4],"size":[1.5,0.7,2],"rotation":[0,-20,0]},
                {"op":"create_box","name":"floor","min":[-8,-0.2,-8],"max":[8,0,8],"material":"grass"},
                {"op":"create_box","name":"plain floor","min":[8,-0.2,-8],"max":[12,0,8]}]
               """);
        (eye, at) = (new Vector3(4, 5, 9), new Vector3(0.5f, 0.5f, -1));
        Shoot("copies", eye, at);
        Shoot("copies-selected", eye, at, [lab.Id("second"), lab.Id("mirrored")], [lab.Id("tilted")], lab.Id("stretched"));
        Shoot("copies-near", new Vector3(5, 1.8f, 3), new Vector3(4, 1, 0), [lab.Id("second")]);
        var block = lab.Scene.Find(lab.Id("floor"))!;
        var picked = LevelSelection.Of(block.Id) with { Editing = ElementKind.Faces };
        Shoot("copies-edit", eye, at, edited: (block, picked, []));
        lab.Do("""{"op":"set_material_color","material":"marble","color":"#3366cc"}""");
        Shoot("copies-recoloured", eye, at);
        lab.Restart();
        Shoot("copies-after-restart", eye, at);
        return;

        void New()
        {
            lab.Restart(lab.Get<ILevelDocuments>().Create());
        }

        void Shoot(string name, Vector3 from, Vector3 to, IReadOnlyCollection<StableId>? selected = null, IReadOnlyCollection<StableId>? others = null,
            StableId hovered = default, (SceneObject, LevelSelection, IReadOnlyList<SolidElement>)? edited = null)
        {
            foreach (var view in Enum.GetValues<LevelView>())
            {
                var camera = view == LevelView.Perspective ? new LevelCamera(from, to, 60) : new LevelCamera(default, to, Vector3.Distance(from, to) / 500);
                var map = new MapView(view, camera, Size);
                // Images and large shapes come from other threads.
                TextureView picture = null!;
                for (var i = 0; i < 40; i++)
                {
                    picture = lab.Draw(map, 1.5f, selected, others, hovered, edited);
                    Thread.Sleep(5);
                }

                Save(lab, picture, Path.Combine(folder, $"{name}-{view}.png"));
            }
        }
    }

    public static void Save(Lab lab, TextureView view, string file)
    {
        var pixels = lab.Read(view);
        // The backdrop shines through a flat view; here it is black.
        for (var i = 0; i < pixels.Length; i += 4)
        {
            for (var channel = 0; channel < 3 && pixels[i + 3] < 255; channel++)
            {
                pixels[i + channel] = (byte)(pixels[i + channel] * pixels[i + 3] / 255);
            }

            pixels[i + 3] = 255;
        }

        File.WriteAllBytes(file, lab.Get<ILevelViewRenderer>().ToPng(new LevelImage(view.Width, view.Height, pixels, [])));
    }

    /// <summary>Prints how much two folders of pictures differ.</summary>
    public static int Compare(string before, string after)
    {
        var reader = new ImageReader();
        var isSame = true;
        foreach (var file in Directory.EnumerateFiles(before, "*.png").Order())
        {
            var other = Path.Combine(after, Path.GetFileName(file));
            if (!File.Exists(other))
            {
                Console.WriteLine($"{Path.GetFileName(file),-45} is missing");
                isSame = false;
                continue;
            }

            var (a, b) = (reader.Read(File.ReadAllBytes(file)), reader.Read(File.ReadAllBytes(other)));
            var (slight, clear, most) = (0, 0, 0);
            for (var i = 0; i < a.Data.Length; i += 4)
            {
                var difference = Enumerable.Range(0, 3).Max(channel => Math.Abs(a.Data[i + channel] - b.Data[i + channel]));
                most = Math.Max(most, difference);
                slight += difference is > 2 and <= 24 ? 1 : 0;
                clear += difference > 24 ? 1 : 0;
            }

            isSame &= clear == 0;
            Console.WriteLine($"{Path.GetFileName(file),-45} {a.Data.Length / 4,9} pixels, slightly different {slight,6}, clearly {clear,6}, most {most,3}");
        }

        return isSame ? 0 : 1;
    }
}
