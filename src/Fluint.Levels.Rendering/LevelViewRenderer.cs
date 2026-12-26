//
// LevelViewRenderer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Rendering;

/// <summary>Draws levels on the processor.</summary>
/// <remarks>
///     The flat views follow the rules of technical drawings: thick dark lines are visible, thin light ones are
///     behind something. With a section, only what is visible is drawn and the cut is dark.
/// </remarks>
public sealed class LevelViewRenderer(ISolidSplitter splitter, ISolidTriangulator triangulator, IMaterialPalette palette, IMaterialImages? images = null, IMaterialScripts? scripts = null) : ILevelViewRenderer
{
    // Surfaces and edges are drawn twice as large and then scaled down, which smooths slanted lines.
    private const int Oversampling = 2;

    private static readonly Color Ink = Color.Gray(0.13f);
    private static readonly Color Hidden = Color.Gray(0.45f);
    private static readonly Color Cut = Color.Gray(0.33f);
    private static readonly Color Marker = new(0.78f, 0.1f, 0.1f);

    public byte[] ToPng(LevelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return PngWriter.Write(image.Width, image.Height, image.Pixels);
    }

    public Steps<byte[]> BeginPng(LevelImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return PngWriter.Begin(image.Width, image.Height, image.Pixels);
    }

    public LevelImage Render(LevelDocument document, LevelViewOptions options)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(options);
        Check(options);

        var notes = new List<string>();
        var scene = SceneModel.Build(document, options, splitter, triangulator, material => Look(document, material, notes));
        var focus = options.Focus ?? scene.Bounds ?? LevelBounds.FromCorners(new(-5, 0, -5), new(5, 3, 5));
        var plot = Plot.For(options, focus);
        var large = new Canvas(options.Width * Oversampling, options.Height * Oversampling);
        large.Clear();
        var rasterizer = new Rasterizer(plot.LargeCamera, large);

        DrawSurfaces(scene, plot.LargeCamera, rasterizer, options);
        if (options.View == LevelView.Perspective)
        {
            DrawGroundGrid(rasterizer, focus, plot.Step);
        }
        else
        {
            DrawGrid(large, plot);
        }

        DrawEdges(scene, plot.LargeCamera, rasterizer, options);
        var canvas = large.ScaleDown(Oversampling);
        if (plot.HasFrame)
        {
            DrawFrame(canvas, plot, options);
        }

        DrawNames(scene, plot, rasterizer, canvas, options, notes);
        return new LevelImage(options.Width, options.Height, canvas.Pixels, notes);
    }

    private SceneMaterial Look(LevelDocument document, string material, List<string> notes)
    {
        var script = scripts?.Load(material); // First, because its colour on the whole is known then.
        notes.AddRange((scripts?.ProblemsOf(material) ?? []).Where(problem => problem.IsError).Take(1).Select(problem => $"{material}: {(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message}"));
        var color = ColorFrom(palette.ColorOf(document, material));
        if (script != null)
        {
            return new SceneMaterial(color, ColorFrom(palette.TintOf(document, material)), Script: (points, looks, _) => scripts!.Calculate(material, points, looks, document.Values.OnlyOneAt),
                Ground: (points, looks, _) => scripts!.Calculate(material, points, looks, document.Values.SmoothAt));
        }

        if (images?.Load(material) is not { } image)
        {
            return new SceneMaterial(color, color);
        }

        if (image.Problem != null && !notes.Contains(image.Problem))
        {
            notes.Add(image.Problem);
        }

        return new SceneMaterial(color, ColorFrom(palette.TintOf(document, material)), image,
            image.Pixels is { } pixels ? new Texture(pixels) : null);

        static Color ColorFrom(MaterialColor color)
        {
            return new Color(color.R / 255f, color.G / 255f, color.B / 255f);
        }
    }

    private static void Check(LevelViewOptions options)
    {
        if (options.Width is < 64 or > 4096 || options.Height is < 64 or > 4096)
        {
            throw new LevelEditException("invalid_size", $"{options.Width} by {options.Height} pixels is not possible.",
                "Use 64 to 4096 pixels for each side.");
        }

        if (!(options.FieldOfView is >= 5 and <= 150))
        {
            throw new LevelEditException("invalid_field_of_view", "The field of view is out of range.",
                "Use 5 to 150 degrees; 50 looks natural.");
        }

        if (options.CameraPosition is { } position && options.CameraTarget is { } target
                                                   && ((Double3)position - target).Length < 1e-4)
        {
            throw new LevelEditException("invalid_camera", "The camera is where it is looking at.",
                "Give a target that is some distance away from the position.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The level
    // ---------------------------------------------------------------------------------------------------------

    private static void DrawSurfaces(SceneModel scene, Camera camera, Rasterizer rasterizer, LevelViewOptions options)
    {
        foreach (var polygon in scene.Polygons)
        {
            if (polygon.Triangles.Length > 0 && camera.Faces(polygon.Corners[0], polygon.Normal))
            {
                rasterizer.Fill(polygon, polygon.IsCut ? (_, _) => Cut
                    : options.View == LevelView.Perspective ? (color, normal) => color.Shade(Light(normal))
                    : (color, _) => color.Mix(Color.White, options.Section == null ? 0.55f : 0.25f));
            }
        }

        rasterizer.FinishScripts();
    }

    // Each of the six directions gets its own brightness, so that neighbouring faces of a box always differ.
    private static float Light(Double3 normal)
    {
        return (float)Math.Clamp(0.74 + 0.26 * normal.Y + 0.12 * normal.Z - 0.07 * normal.X, 0, 1);
    }

    private static void DrawEdges(SceneModel scene, Camera camera, Rasterizer rasterizer, LevelViewOptions options)
    {
        var showHidden = options.View != LevelView.Perspective && options.Section == null;
        var edges = scene.Edges.Where(edge => IsDrawn(edge, camera, showHidden)).ToList();
        if (showHidden)
        {
            foreach (var edge in edges)
            {
                rasterizer.Line(edge.A, edge.B, Hidden, 0.75f, true, 1);
            }
        }

        if (options.View != LevelView.Perspective)
        {
            foreach (var edge in scene.Edges.Where(edge => IsSeam(edge, camera)))
            {
                rasterizer.Line(edge.A, edge.B, Ink, 0.3f, false, 1);
            }
        }

        foreach (var edge in edges)
        {
            rasterizer.Line(edge.A, edge.B, Ink, 1);
        }
    }

    // A line wherever the surface bends, and where something round is the outline.
    private static bool IsDrawn(SceneEdge edge, Camera camera, bool showHidden)
    {
        if (edge.Left is not { } left || edge.Right is not { } right)
        {
            return true;
        }

        var (facesLeft, facesRight) = (camera.Faces(edge.A, left), camera.Faces(edge.A, right));
        return (facesLeft || facesRight || showHidden) && (edge.IsSoft ? facesLeft != facesRight : Double3.Dot(left, right) < SolidShading.Flattest);
    }

    // A thin line in views that have no light to show what is round.
    private static bool IsSeam(SceneEdge edge, Camera camera)
    {
        return edge is { IsSeam: true, Left: { } left, Right: { } right } && camera.Faces(edge.A, left) && camera.Faces(edge.A, right);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Grid and frame
    // ---------------------------------------------------------------------------------------------------------

    private static void DrawGroundGrid(Rasterizer rasterizer, LevelBounds focus, double step)
    {
        var (x0, x1) = (Math.Floor(focus.Min.X / step) - 1, Math.Ceiling(focus.Max.X / step) + 1);
        var (z0, z1) = (Math.Floor(focus.Min.Z / step) - 1, Math.Ceiling(focus.Max.Z / step) + 1);
        double y = focus.Min.Y;
        for (var i = x0; i <= x1; i++)
        {
            rasterizer.Line(new Double3(i * step, y, z0 * step), new Double3(i * step, y, z1 * step), Color.Gray(0.55f), 0.45f);
        }

        for (var i = z0; i <= z1; i++)
        {
            rasterizer.Line(new Double3(x0 * step, y, i * step), new Double3(x1 * step, y, i * step), Color.Gray(0.55f), 0.45f);
        }
    }

    private static void DrawGrid(Canvas large, Plot plot)
    {
        foreach (var (step, opacity) in new[] { (plot.Step / plot.Subdivisions, 0.10f), (plot.Step, 0.24f) })
        {
            foreach (var (_, x) in plot.LinesAcross(step))
            {
                large.Fill((int)Math.Round(x * Oversampling), plot.Top * Oversampling, 1, (plot.Bottom - plot.Top) * Oversampling,
                    new Color(0.1f, 0.2f, 0.45f), opacity);
            }

            foreach (var (_, y) in plot.LinesDown(step))
            {
                large.Fill(plot.Left * Oversampling, (int)Math.Round(y * Oversampling), (plot.Right - plot.Left) * Oversampling, 1,
                    new Color(0.1f, 0.2f, 0.45f), opacity);
            }
        }
    }

    private static void DrawFrame(Canvas canvas, Plot plot, LevelViewOptions options)
    {
        var (title, across, down) = options.View switch
        {
            LevelView.Top => ("TOP", "X (east >)", "Z (south v)"),
            LevelView.Bottom => ("BOTTOM, looking up", "X (east >)", "Z (south ^)"),
            LevelView.Front => ("FRONT, looking north", "X (east >)", "Y (up ^)"),
            LevelView.Back => ("BACK, looking south", "X (< east)", "Y (up ^)"),
            LevelView.Left => ("LEFT, looking east", "Z (south >)", "Y (up ^)"),
            LevelView.Right => ("RIGHT, looking west", "Z (< south)", "Y (up ^)"),
            _ => ("3D", "", "")
        };
        if (options.Section is { } section)
        {
            title += $", cut at {(options.View switch { LevelView.Front or LevelView.Back => "Z", LevelView.Left or LevelView.Right => "X", _ => "Y" })}={Number(section)}";
        }

        title += $"  grid {Number(plot.Step)} m";
        if (options.View == LevelView.Perspective)
        {
            var eye = plot.Camera.Position;
            title += $"  camera ({Number(Math.Round(eye.X, 1))}, {Number(Math.Round(eye.Y, 1))}, {Number(Math.Round(eye.Z, 1))})";
        }

        // Clear what was drawn outside of the frame.
        canvas.Fill(0, 0, canvas.Width, plot.Top, Color.White);
        canvas.Fill(0, plot.Bottom, canvas.Width, canvas.Height - plot.Bottom, Color.White);
        canvas.Fill(0, 0, plot.Left, canvas.Height, Color.White);
        canvas.Fill(plot.Right, 0, canvas.Width - plot.Right, canvas.Height, Color.White);

        var scale = Canvas.TextWidth(title) + 16 <= canvas.Width ? 2 : 1;
        canvas.Text(8, 8, title, Ink, scale);
        if (options.View == LevelView.Perspective)
        {
            DrawCompass(canvas, plot);
            return;
        }

        canvas.Line(plot.Left, plot.Top, plot.Right, plot.Top, Ink);
        canvas.Line(plot.Left, plot.Bottom, plot.Right, plot.Bottom, Ink);
        canvas.Line(plot.Left, plot.Top, plot.Left, plot.Bottom, Ink);
        canvas.Line(plot.Right, plot.Top, plot.Right, plot.Bottom, Ink);

        var free = 0;
        foreach (var (value, x) in plot.LinesAcross(plot.Step))
        {
            var text = Number(value);
            var at = (int)Math.Round(x) - Canvas.TextWidth(text) / 2;
            if (at >= free && at + Canvas.TextWidth(text) <= canvas.Width)
            {
                canvas.Line(x, plot.Bottom, x, plot.Bottom + 4, Ink);
                canvas.Text(at, plot.Bottom + 7, text, Ink);
                free = at + Canvas.TextWidth(text) + 8;
            }
        }

        foreach (var (value, y) in plot.LinesDown(plot.Step))
        {
            var text = Number(value);
            canvas.Line(plot.Left - 4, y, plot.Left, y, Ink);
            canvas.Text(plot.Left - 7 - Canvas.TextWidth(text), (int)Math.Round(y) - PixelFont.Height, text, Ink);
        }

        canvas.Text((plot.Left + plot.Right - Canvas.TextWidth(across)) / 2, canvas.Height - PixelFont.Height * 2 - 4, across, Ink);
        canvas.Text(8, plot.Top - PixelFont.Height * 2 - 3, down, Ink);
    }

    // Three arrows that show where the axes point in a 3D view.
    private static void DrawCompass(Canvas canvas, Plot plot)
    {
        var (x, y) = (70, canvas.Height - 70);
        var eye = plot.Camera.ToView(plot.Camera.Position);
        foreach (var (name, direction, color) in new[]
                 {
                     ("X east", new Double3(1, 0, 0), new Color(0.8f, 0.15f, 0.15f)),
                     ("Y up", new Double3(0, 1, 0), new Color(0.1f, 0.55f, 0.15f)),
                     ("Z south", new Double3(0, 0, 1), new Color(0.15f, 0.3f, 0.85f))
                 })
        {
            var view = plot.Camera.ToView(plot.Camera.Position + direction) - eye;
            var (dx, dy) = (view.X * 38, -view.Y * 38);
            canvas.Line(x, y, x + dx, y + dy, color);
            canvas.Line(x + 1, y, x + dx + 1, y + dy, color);
            canvas.Text((int)(x + dx * 1.3) - Canvas.TextWidth(name, 1) / 2, (int)(y + dy * 1.3) - 3, name, color, 1);
        }
    }

    private static string Number(double value)
    {
        // Adding zero turns -0 into 0.
        return (Math.Round(value, 4) + 0.0).ToString("0.####", CultureInfo.InvariantCulture);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Entities and names
    // ---------------------------------------------------------------------------------------------------------

    private static void DrawNames(SceneModel scene, Plot plot, Rasterizer rasterizer, Canvas canvas, LevelViewOptions options,
        List<string> notes)
    {
        // Names must not cover the lines and coordinates of the frame.
        var labels = new LabelPlacer(canvas, plot.Left + 1, plot.Top + 1, plot.Right, plot.Bottom);
        if (options.View == LevelView.Perspective && plot.HasFrame)
        {
            labels.Reserve(0, canvas.Height - 135, 135, 135); // The compass.
        }

        var markers = new Dictionary<int, (int X, int Y, bool IsHidden)>();
        foreach (var marker in scene.Markers)
        {
            var isHidden = !rasterizer.IsVisible(marker.Position);
            if (DrawMarker(marker, isHidden, plot, canvas) is { } spot)
            {
                markers[marker.Owner] = (spot.X, spot.Y, isHidden);
                labels.Reserve(spot.X - 8, spot.Y - 8, 17, 17);
            }
        }

        if (markers.Values.Any(marker => marker.IsHidden))
        {
            notes.Add("Entities drawn as an outline are behind or inside something.");
        }

        if (options.Labels != LevelLabels.None && plot.HasFrame)
        {
            var visible = FindVisibleSpots(scene, rasterizer, plot);
            var hidden = plot.ShowsHidden ? FindHiddenSpots(scene, plot) : [];
            var noRoom = new List<string>();
            var unseen = new List<string>();
            for (var owner = 0; owner < scene.Names.Count; owner++)
            {
                var name = scene.Names[owner];
                if (markers.TryGetValue(owner, out var marker))
                {
                    Place(marker.X, marker.Y, Marker, true);
                }
                else if (visible.TryGetValue(owner, out var spot))
                {
                    Place(spot.X, spot.Y, Ink, false);
                }
                else if (hidden.TryGetValue(owner, out spot))
                {
                    Place(spot.X, spot.Y, Hidden, false);
                }
                else
                {
                    unseen.Add(name);
                }

                void Place(int x, int y, Color color, bool beside)
                {
                    if (!labels.Place(name, x, y, color, beside))
                    {
                        noRoom.Add(name);
                    }
                }
            }

            AddNote("No room for the names of", noRoom);
            AddNote("Not visible from here", unseen);
        }

        AddNote("Entities on the removed side of the section", scene.CutAway);

        void AddNote(string about, List<string> names)
        {
            if (names.Count > 0)
            {
                notes.Add($"{about}: {string.Join(", ", names)}.");
            }
        }
    }

    private static (int X, int Y)? DrawMarker(SceneMarker marker, bool isHidden, Plot plot, Canvas canvas)
    {
        var view = plot.Camera.ToView(marker.Position);
        if (plot.Camera.IsPerspective && view.Z < Camera.Near)
        {
            return null;
        }

        var at = plot.Camera.ToScreen(view);
        if (!(at.X >= plot.Left && at.X < plot.Right && at.Y >= plot.Top && at.Y < plot.Bottom))
        {
            return null;
        }

        // A short line shows where the entity faces, except when that is straight towards or away from the viewer.
        var towards = plot.Camera.ToView(marker.Position + marker.Facing) - view;
        canvas.Line(at.X, at.Y, at.X + towards.X * 20, at.Y - towards.Y * 20, Marker);
        canvas.Line(at.X + 1, at.Y, at.X + towards.X * 20 + 1, at.Y - towards.Y * 20, Marker);

        var (x, y) = ((int)at.X, (int)at.Y);
        for (var dy = -6; dy <= 6; dy++)
        {
            for (var dx = -6; dx <= 6; dx++)
            {
                var distance = Math.Abs(dx) + Math.Abs(dy);
                if (distance <= 6)
                {
                    canvas.Blend(x + dx, y + dy, distance == 6 || (isHidden && distance < 4) ? Color.White : Marker);
                }
            }
        }

        return (x, y);
    }

    /// <summary>
    ///     For each name the pixel to write it at: the middle of the widest empty part of what can be seen of it. The
    ///     centre would not do: the centre of a room is often where the pillar is.
    /// </summary>
    private static Dictionary<int, (int X, int Y)> FindVisibleSpots(SceneModel scene, Rasterizer rasterizer, Plot plot)
    {
        var (width, height) = (plot.Right - plot.Left, plot.Bottom - plot.Top);
        var room = new int[width * height];

        // How many steps it is from each pixel to the next thing or the border, found by walking over the picture
        // once in each direction (a "distance transform").
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                room[y * width + x] = Math.Min(Next(x, y, -1, 0), Next(x, y, 0, -1));
            }
        }

        var best = new Dictionary<int, (int X, int Y)>();
        var sizes = new int[scene.Names.Count];
        for (var y = height - 1; y >= 0; y--)
        {
            for (var x = width - 1; x >= 0; x--)
            {
                var i = y * width + x;
                room[i] = Math.Min(room[i], Math.Min(Next(x, y, 1, 0), Next(x, y, 0, 1)));
                var owner = OwnerAt(x, y);
                if (owner != Rasterizer.Nobody && room[i] > sizes[owner])
                {
                    sizes[owner] = room[i];
                    best[owner] = (plot.Left + x, plot.Top + y);
                }
            }
        }

        return best;

        int OwnerAt(int x, int y)
        {
            return rasterizer.OwnerAt((plot.Left + x) * Oversampling, (plot.Top + y) * Oversampling);
        }

        int Next(int x, int y, int dx, int dy)
        {
            var (nx, ny) = (x + dx, y + dy);
            return nx < 0 || ny < 0 || nx >= width || ny >= height || OwnerAt(nx, ny) != OwnerAt(x, y) ? 1 : room[ny * width + nx] + 1;
        }
    }

    // The flat views without a section show hidden things as thin lines. Those get their name in the middle.
    private static Dictionary<int, (int X, int Y)> FindHiddenSpots(SceneModel scene, Plot plot)
    {
        var spots = new Dictionary<int, (int X, int Y)>();
        foreach (var group in scene.Polygons.GroupBy(polygon => polygon.Owner))
        {
            var points = group.SelectMany(polygon => polygon.Corners)
                .Select(corner => plot.Camera.ToScreen(plot.Camera.ToView(corner))).ToList();
            var (x, y) = ((points.Min(p => p.X) + points.Max(p => p.X)) / 2, (points.Min(p => p.Y) + points.Max(p => p.Y)) / 2);
            if (x >= plot.Left && x < plot.Right && y >= plot.Top && y < plot.Bottom)
            {
                spots[group.Key] = ((int)x, (int)y);
            }
        }

        return spots;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Where the level is in the picture and at which size.</summary>
    private sealed class Plot
    {
        private Double3 _center;
        private Double3 _right;
        private Double3 _up;

        public required Camera Camera { get; init; }

        /// <summary>The same view for the canvas that is larger by <see cref="Oversampling" />.</summary>
        public required Camera LargeCamera { get; init; }

        public required int Left { get; init; }

        public required int Top { get; init; }

        public required int Right { get; init; }

        public required int Bottom { get; init; }

        /// <summary>Whether there is room for coordinates and names at all.</summary>
        public required bool HasFrame { get; init; }

        public required bool ShowsHidden { get; init; }

        /// <summary>Metres between two numbered grid lines, and into how many parts that is divided.</summary>
        public double Step { get; private init; }

        public int Subdivisions { get; private init; }

        public static Plot For(LevelViewOptions options, LevelBounds focus)
        {
            var hasFrame = Math.Min(options.Width, options.Height) >= 256;
            return options.View == LevelView.Perspective ? ForPerspective(options, focus, hasFrame) : ForFlat(options, focus, hasFrame);
        }

        private static Plot ForPerspective(LevelViewOptions options, LevelBounds focus, bool hasFrame)
        {
            Double3 target = options.CameraTarget ?? focus.Center;
            var position = options.CameraPosition is { } given ? given : FindPosition();
            if (options.CameraPosition == null && options.CameraTarget == null)
            {
                Center();
            }

            if ((target - position).Length < 1e-4)
            {
                target = position + new Double3(0, 0, -1);
            }

            var (step, subdivisions) = NiceStep(Math.Max(focus.Size.X, focus.Size.Z) / 12.0);
            return new Plot
            {
                Camera = Camera.Perspective(position, target, options.FieldOfView, options.Width, options.Height),
                LargeCamera = Camera.Perspective(position, target, options.FieldOfView, options.Width * Oversampling,
                    options.Height * Oversampling),
                Left = 0, Top = hasFrame ? 28 : 0, Right = options.Width, Bottom = options.Height, HasFrame = hasFrame,
                ShowsHidden = false, Step = step, Subdivisions = subdivisions
            };

            // What is near looks larger, so the middle of the box is not in the middle of the picture. Move the camera
            // sideways until it is; each round gets closer.
            void Center()
            {
                for (var round = 0; round < 4; round++)
                {
                    var probe = Camera.Perspective(position, target, options.FieldOfView, options.Width, options.Height);
                    var points = focus.Corners().Select(corner => probe.ToScreen(probe.ToView(corner))).ToList();
                    var x = (points.Min(p => p.X) + points.Max(p => p.X) - options.Width) / 2;
                    var y = (points.Min(p => p.Y) + points.Max(p => p.Y) - options.Height) / 2;
                    var shift = probe.ToWorldDirection(x, -y) * ((target - position).Length / probe.Scale);
                    (position, target) = (position + shift, target + shift);
                }
            }

            // From above the south-east corner, as far away as needed to see every corner of the box.
            Double3 FindPosition()
            {
                var direction = new Double3(0.55, 0.75, 0.8).Normalized();
                var probe = Camera.Perspective(target + direction, target, options.FieldOfView, options.Width, options.Height);
                var limitY = Math.Tan(options.FieldOfView * Math.PI / 360) * 0.88;
                var limitX = limitY * options.Width / options.Height;
                var distance = 1.0;
                foreach (var corner in focus.Corners())
                {
                    var view = probe.ToView(corner);
                    var needed = Math.Max(Math.Abs(view.X) / limitX, Math.Abs(view.Y) / limitY);
                    distance = Math.Max(distance, needed - (view.Z - 1));
                }

                return target + direction * distance;
            }
        }

        private static Plot ForFlat(LevelViewOptions options, LevelBounds focus, bool hasFrame)
        {
            var (left, top, right, bottom) = hasFrame
                ? (76, 52, options.Width - 24, options.Height - 48)
                : (0, 0, options.Width, options.Height);
            var (across, up, _) = Camera.Axes(options.View);
            var sizeX = Math.Max(1, Math.Abs(Double3.Dot(focus.Size, across)));
            var sizeY = Math.Max(1, Math.Abs(Double3.Dot(focus.Size, up)));
            var scale = Math.Min((right - left) / sizeX, (bottom - top) / sizeY) * 0.92;
            var (centerX, centerY) = ((left + right) / 2.0, (top + bottom) / 2.0);
            var (step, subdivisions) = NiceStep(56 / scale);
            return new Plot
            {
                Camera = Camera.Orthographic(options.View, focus.Center, scale, centerX, centerY),
                LargeCamera = Camera.Orthographic(options.View, focus.Center, scale * Oversampling, centerX * Oversampling,
                    centerY * Oversampling),
                Left = left, Top = top, Right = right, Bottom = bottom, HasFrame = hasFrame,
                ShowsHidden = options.Section == null, Step = step, Subdivisions = subdivisions,
                _center = focus.Center, _right = across, _up = up
            };
        }

        /// <summary>The smallest of 1, 2, 5, 10, 20, 50... (or 0.5, 0.2, ...) that is at least this much.</summary>
        private static (double Step, int Subdivisions) NiceStep(double atLeast)
        {
            var power = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(atLeast, 1e-6))));
            foreach (var factor in new[] { 1, 2, 5 })
            {
                if (factor * power >= atLeast * 0.999)
                {
                    return (factor * power, factor == 5 ? 5 : 4);
                }
            }

            return (10 * power, 4);
        }

        /// <summary>The coordinate and pixel of each vertical grid line.</summary>
        public IEnumerable<(double Value, double Pixel)> LinesAcross(double step)
        {
            // From behind and from the right the coordinates grow to the left.
            var sign = _right.X + _right.Y + _right.Z;
            var middle = Double3.Dot(_center, _right) * sign;
            var half = (Right - Left) / 2.0 / Camera.Scale;
            return Lines(step, middle - half, middle + half, value => (Left + Right) / 2.0 + (value - middle) * sign * Camera.Scale);
        }

        /// <summary>The coordinate and pixel of each horizontal grid line.</summary>
        public IEnumerable<(double Value, double Pixel)> LinesDown(double step)
        {
            // In the top view the picture's "up" is -Z, so Z grows downwards.
            var sign = _up.X + _up.Y + _up.Z;
            var middle = Double3.Dot(_center, _up) * sign;
            var half = (Bottom - Top) / 2.0 / Camera.Scale;
            return Lines(step, middle - half, middle + half, value => (Top + Bottom) / 2.0 - (value - middle) * sign * Camera.Scale);
        }

        private static IEnumerable<(double, double)> Lines(double step, double from, double to, Func<double, double> pixel)
        {
            for (var i = Math.Ceiling(from / step); i * step <= to; i++)
            {
                yield return (i * step, pixel(i * step));
            }
        }
    }
}
