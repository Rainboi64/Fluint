//
// Icons.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>The icons of the map editor. The numbers go from -10 to 10, with the middle of the icon at 0.</summary>
internal static class Icons
{
    public static readonly PanelIcon Select = new("select", []) { Areas = [Line((-5, -8), (-5, 6), (5, 2.5f)), Bar((-1, 2), (2.5f, 8), 2.6f)] };

    /// <summary>A cube seen from above a corner.</summary>
    public static readonly PanelIcon Block = new("block",
        [Loop((0, -8), (7, -4), (7, 4), (0, 8), (-7, 4), (-7, -4)), Line((-7, -4), (0, 0), (7, -4)), Line((0, 0), (0, 8))]);

    /// <summary>A block with a filled top: a copy of a prefab.</summary>
    public static readonly PanelIcon Copy = new("copy of a prefab", Block.Lines) { Areas = [Line((0, -8), (7, -4), (0, 0), (-7, -4))] };

    /// <summary>A stem with two leaves: something that has grown.</summary>
    public static readonly PanelIcon Living = new("living",
        [Line((0, 8), (0, -1)), Loop((0, 1), (-1, -4), (-7, -6), (-6, -1)), Loop((0, -1), (1, -6), (7, -8), (6, -3))]);

    public static readonly PanelIcon Brush = new("brush", [Loop((8, -8), (0, 3), (-3, 0))]) { Areas = [Loop((-1, 4), (-4, 1), (-7, 4), (-8, 8), (-4, 7.5f))] };

    /// <summary>Two squares with what they share filled.</summary>
    public static readonly PanelIcon Combine = new("combine", [Square(-2.5f, -2.5f, 5), Square(2.5f, 2.5f, 5)]) { Areas = [Line((-2.5f, -2.5f), (2.5f, -2.5f), (2.5f, 2.5f), (-2.5f, 2.5f))] };

    /// <summary>What a field with a list has at its right end.</summary>
    public static readonly PanelIcon Open = new("open", [Line((-5, -2.5f), (0, 2.5f), (5, -2.5f))]);

    public static readonly PanelIcon Menu = new("menu", [Line((-6, -4), (6, -4)), Line((-6, 0), (6, 0)), Line((-6, 4), (6, 4))]);

    /// <summary>A keyboard with two rows of keys and the space bar.</summary>
    public static readonly PanelIcon Keys = new("keys",
        [Loop((-8, -5), (8, -5), (8, 5), (-8, 5)), Line((-5, -2), (-4, -2)), Line((-1.5f, -2), (-0.5f, -2)), Line((2, -2), (3, -2)), Line((5, -2), (5.6f, -2)), Line((-3.5f, 2), (3.5f, 2))]);

    public static readonly PanelIcon Back = new("back", [Line((7, 0), (-7, 0)), Line((-2, -5), (-7, 0), (-2, 5))]);

    public static readonly PanelIcon Move = new("move",
    [
        Line((-8, 0), (8, 0)), Line((0, -8), (0, 8)),
        Line((5.5f, -2.5f), (8, 0), (5.5f, 2.5f)), Line((-5.5f, -2.5f), (-8, 0), (-5.5f, 2.5f)),
        Line((-2.5f, 5.5f), (0, 8), (2.5f, 5.5f)), Line((-2.5f, -5.5f), (0, -8), (2.5f, -5.5f))
    ]);

    public static readonly PanelIcon Rotate = new("rotate", [Arc(6.5f, -50, 230)]) { Areas = [Line((0.5f, -8.5f), (7.5f, -7.5f), (4.5f, -1.5f))] };

    public static readonly PanelIcon Resize = new("resize",
        [Loop((-7, -1), (1, -1), (1, 7), (-7, 7)), Line((2.5f, -2.5f), (7.5f, -7.5f)), Line((3, -7.5f), (7.5f, -7.5f), (7.5f, -3))]);

    public static readonly PanelIcon Magnet = new("magnet", [Arc(6, 180, 360), Line((-6, 0), (-6, 6)), Line((6, 0), (6, 6))])
    {
        Areas = [Bar((-6, 4), (-6, 7), 4), Bar((6, 4), (6, 7), 4)]
    };

    public static readonly PanelIcon Four = new("four views", [Square(-4, -4, 3), Square(4, -4, 3), Square(-4, 4, 3), Square(4, 4, 3)]);

    public static readonly PanelIcon One = new("one view", [Square(0, 0, 7)]);

    public static readonly PanelIcon Undo = new("undo", Turn(1));

    public static readonly PanelIcon Redo = new("redo", Turn(-1));

    public static readonly PanelIcon Group = new("group", [Loop((-7, -5), (-2, -5), (0, -3), (7, -3), (7, 6), (-7, 6))]);

    /// <summary>One that is there, and two that follow it.</summary>
    public static readonly PanelIcon Repeat = new("repeat", [Square(-5, 3, 2.8f), Square(0.5f, 0, 2.8f), Square(6, -3, 2.8f)]) { Areas = [Line((-7.8f, 0.2f), (-2.2f, 0.2f), (-2.2f, 5.8f), (-7.8f, 5.8f))] };

    /// <summary>A sheet of paper with a folded corner.</summary>
    public static readonly PanelIcon Script = new("script", [Square(-6, -4, 2.5f), Square(6, 0, 2.5f), Square(-6, 5, 2.5f), Line((-3.5f, -4), (0, -4), (0, 0), (3.5f, 0)), Line((-3.5f, 5), (0, 5), (0, 0))]);

    public static readonly PanelIcon Material = new("material", [Square(0, 0, 7), Line((-7, 0), (7, 0)), Line((0, -7), (0, 0)), Line((-3.5f, 0), (-3.5f, 7)), Line((3.5f, 0), (3.5f, 7))]);

    public static readonly PanelIcon File = new("file", [Loop((-5, -8), (2, -8), (6, -4), (6, 8), (-5, 8)), Line((2, -8), (2, -4), (6, -4))]);

    public static readonly PanelIcon Entity = new("entity", [Loop((0, -7), (6, 0), (0, 7), (-6, 0))]) { Areas = [Arc(1.8f, 0, 330)] };

    public static readonly PanelIcon Layer = new("layer", [Loop((0, -6), (7, -2.5f), (0, 1), (-7, -2.5f)), Line((-7, 2), (0, 5.5f), (7, 2))]);

    public static readonly PanelIcon Shown = new("shown", [Eye()]) { Areas = [Arc(2.4f, 0, 330)] };

    public static readonly PanelIcon Hidden = new("hidden", [Eye(), Line((-6, 6), (6, -6))]);

    public static readonly PanelIcon Add = new("add", [Line((-6, 0), (6, 0)), Line((0, -6), (0, 6))]);

    public static readonly PanelIcon Remove = new("remove", [Line((-4, -4), (4, 4)), Line((-4, 4), (4, -4))]);

    public static readonly PanelIcon Frame = new("show", [Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1)]) { Areas = [Arc(2.4f, 0, 330)] };

    /// <summary>A block with one corner pulled out.</summary>
    public static readonly PanelIcon Edit = new("edit", [Loop((-7, -3), (3, -3), (3, 7), (-7, 7)), Line((-7, -3), (6, -6), (3, 7))]) { Areas = [Dot(6, -6)] };

    public static readonly PanelIcon Corners = new("corners", [Square(0, 0, 6)]) { Areas = [Dot(-6, -6), Dot(6, -6), Dot(6, 6), Dot(-6, 6)] };

    public static readonly PanelIcon Edges = new("edges", [Square(0, 0, 6)]) { Areas = [Bar((6, -7), (6, 7), 3.4f)] };

    public static readonly PanelIcon Faces = new("faces", [Square(0, 0, 7)]) { Areas = [Line((-4.5f, -4.5f), (4.5f, -4.5f), (4.5f, 4.5f), (-4.5f, 4.5f))] };

    /// <summary>A block that grows out of another one.</summary>
    public static readonly PanelIcon Extrude = new("extrude",
        [Loop((-7, 1), (7, 1), (7, 7), (-7, 7)), Line((-3.5f, 1), (-3.5f, -3), (3.5f, -3), (3.5f, 1)), Line((0, -3), (0, -9)), Line((-2.5f, -6.5f), (0, -9), (2.5f, -6.5f))]);

    /// <summary>A face inside of a face.</summary>
    public static readonly PanelIcon Inset = new("inset", [Square(0, 0, 7), Square(0, 0, 3), Line((-7, -7), (-3, -3)), Line((7, -7), (3, -3)), Line((7, 7), (3, 3)), Line((-7, 7), (-3, 3))]);

    /// <summary>A block with one round corner, and the corner that was there.</summary>
    public static readonly PanelIcon Round = new("round", [Loop((-7, -7), (-1, -7), (2.1f, -6.4f), (4.7f, -4.7f), (6.4f, -2.1f), (7, 1), (7, 7), (-7, 7)), Line((3.5f, -7), (7, -7), (7, -3.5f))]);

    /// <summary>Two bars on one pin.</summary>
    public static readonly PanelIcon Joint = new("joint", [Line((-8, 5), (-2, 1)), Line((2, 2), (7, 7)), Line((8, -7), (2, -2)), Arc(2.8f, 0, 360)]);

    /// <summary>A line on which things are put, between two others.</summary>
    public static readonly PanelIcon Guide = new("guide", [Line((-8, 5), (-4.5f, 2.8f)), Line((-1.75f, 1.1f), (1.75f, -1.1f)), Line((4.5f, -2.8f), (8, -5))]);

    /// <summary>A line between two ends, with the slanted ticks of a drawing.</summary>
    public static readonly PanelIcon Dimension = new("dimension", [Line((-7, -5), (-7, 5)), Line((7, -5), (7, 5)), Line((-7, 0), (7, 0)), Line((-9, 2), (-5, -2)), Line((5, 2), (9, -2))]);

    /// <summary>Two hills, seen from the side.</summary>
    public static readonly PanelIcon Surface = new("surface", [Line((-8, 3), (-5, -2), (-2.5f, -4), (0, -1), (2, 1), (4.5f, -1), (8, 2)), Line((-8, 7), (8, 7)), Line((-8, 3), (-8, 7)), Line((8, 2), (8, 7))]);

    public static PanelIcon Of(ElementKind kind)
    {
        return kind switch
        {
            ElementKind.Corners => Corners,
            ElementKind.Edges => Edges,
            _ => Faces
        };
    }

    public static PanelIcon Of(LevelObjectKind kind, string? entity)
    {
        return kind switch
        {
            LevelObjectKind.Group => Group,
            LevelObjectKind.Repeat => Repeat,
            LevelObjectKind.Layer => Layer,
            LevelObjectKind.Copy => Copy,
            LevelObjectKind.Living => Living,
            LevelObjectKind.Joint => Joint,
            LevelObjectKind.Guide => Guide,
            LevelObjectKind.Dimension => Dimension,
            LevelObjectKind.Surface when entity == null => Surface,
            _ => entity == null ? Block : Entity
        };
    }

    public static PanelIcon Of(FileEntry file)
    {
        return file.IsFolder ? Group : FilePaths.KindOf(file.Name) switch
        {
            FileKind.Levels => Block,
            FileKind.Prefabs => Copy,
            FileKind.Scripts => Script,
            FileKind.Materials => Material,
            _ => File
        };
    }

    public static PanelIcon Of(MapGizmo gizmo)
    {
        return gizmo switch
        {
            MapGizmo.Move => Move,
            MapGizmo.Rotate => Rotate,
            _ => Resize
        };
    }

    private static Vector2 At(float x, float y)
    {
        return new Vector2(x / 20 + 0.5f, y / 20 + 0.5f);
    }

    private static Vector2[] Line(params (float X, float Y)[] points)
    {
        return [.. points.Select(point => At(point.X, point.Y))];
    }

    private static Vector2[] Loop(params (float X, float Y)[] points)
    {
        return Line([.. points, points[0]]);
    }

    private static Vector2[] Square(float x, float y, float half)
    {
        return Loop((x - half, y - half), (x + half, y - half), (x + half, y + half), (x - half, y + half));
    }

    private static Vector2[] Dot(float x, float y)
    {
        const float half = 2.2f;
        return Line((x - half, y - half), (x + half, y - half), (x + half, y + half), (x - half, y + half));
    }

    private static Vector2[] Corner(int x, int y)
    {
        return Line((x * 7, y * 3), (x * 7, y * 7), (x * 3, y * 7));
    }

    // A line that is thicker than the others.
    private static Vector2[] Bar((float X, float Y) from, (float X, float Y) to, float width)
    {
        var (x, y) = (to.X - from.X, to.Y - from.Y);
        var scale = width / 2 / MathF.Sqrt(x * x + y * y);
        (x, y) = (x * scale, y * scale);
        return Line((from.X - y, from.Y + x), (from.X + y, from.Y - x), (to.X + y, to.Y - x), (to.X - y, to.Y + x));
    }

    // In degrees, clockwise from the right. As an area it is closed by itself.
    private static Vector2[] Arc(float radius, float from, float to)
    {
        var steps = Math.Max((int)((to - from) / 15), 11);
        return [.. Enumerable.Range(0, steps + 1).Select(i => (from + (to - from) * i / steps) * MathF.PI / 180).Select(angle => At(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius))];
    }

    private static IReadOnlyList<Vector2[]> Turn(int side)
    {
        return
        [
            Line((side * -2.5f, -7), (side * -6.5f, -3), (side * -2.5f, 1)),
            Line((side * -6.5f, -3), (side * 2, -3), (side * 5.5f, -1), (side * 6.5f, 2), (side * 5.5f, 5), (side * 2, 7), (side * -2, 7))
        ];
    }

    private static Vector2[] Eye()
    {
        return [.. Lid(-1), .. Lid(1).Skip(1)];

        // -1 is the upper one, from left to right, and 1 the lower one back.
        static IEnumerable<Vector2> Lid(int side)
        {
            return Enumerable.Range(0, 9).Select(i => i / 8f).Select(t => At(side * (7.5f - 15 * t), side * 16 * t * (1 - t)));
        }
    }
}
