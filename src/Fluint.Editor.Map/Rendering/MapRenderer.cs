//
// MapRenderer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Draws the level into one picture per view. The panels and the grid of the flat views are drawn around it with ImGui.</summary>
/// <remarks>
///     A view is only drawn again when something in it changed. An editor waits for its user most of the time, and a laptop
///     should stay cool meanwhile.
/// </remarks>
internal sealed class MapRenderer : IDisposable
{
    private const float Pull = 0.0015f;

    // How much of the rest of the level is left in Edit mode: of its lines, and in 3D of everything.
    private const float FadedLines = 0.22f, Veil = 0.78f;

    // The same while the person is inside of a group. What is outside can still be clicked, so it fades less.
    private const float OutsideLines = 0.35f, OutsideVeil = 0.55f;

    // Many lines close together become a grey spot. So from the first distance on, in metres, those that are short on the screen
    // fade, fully from the second one on. They are gone at the third number of points and whole at the last. Of a far house the
    // walls and doors stay, of a far tree the leaves lose their edges.
    private static readonly Vector4 ShortLines = new(20, 60, 5, 40);

    private readonly ICommandList _commands;
    private readonly IConstantBuffer _faceConstants;
    private readonly IPipeline _faces;
    private readonly IGraphicsFactory _factory;
    private readonly LineBatch _block;
    private readonly SkinBatch _blockSkins;
    private readonly LevelGeometry _geometry;
    private readonly LineBatch _grid;
    private readonly LineBatch _highlights;
    private readonly IPipeline _hiddenLines;
    private readonly IConstantBuffer _lineConstants;
    private readonly IPipeline _lines;
    private readonly List<IDisposable> _owned = [];
    private readonly ISampler _repeating;
    private readonly IConstantBuffer _skinConstants;
    private readonly IPipeline _skins;
    private readonly IPipeline _spatialLines;
    private readonly Dictionary<LevelView, Target> _targets = [];
    private readonly MaterialTextures _textures;
    private readonly IPipeline _tint;
    private readonly LineBatch _boxes;
    private readonly LineBatch _outlines;
    private readonly LineBatch _veil;
    private readonly IPipeline _veiled;
    private (int, int) _gridAt = (int.MinValue, 0);
    private int _gridPalette = -1;
    private float _gridStep;
    private int _highlightVersion;
    private bool _isEditing;
    private StableId _inside;
    private (int Scene, int Materials, int Palette, StableId Inside) _blockOf;
    private string _highlightsOf = "";
    private float _outlineDepth;
    private Palette _palette;
    private int _sceneVersion = -1;

    public MapRenderer(IGraphicsFactory factory, IMaterialPalette materials, Palette palette, IMaterialImages? images = null)
    {
        _palette = palette;
        _factory = factory;
        _textures = Own(new MaterialTextures(factory, materials, images));
        _geometry = new LevelGeometry(factory, materials, _textures);
        _grid = new LineBatch(factory);
        _highlights = new LineBatch(factory);
        _block = new LineBatch(factory);
        _blockSkins = new SkinBatch(factory);
        _veil = new LineBatch(factory);
        _outlines = new LineBatch(factory);
        _boxes = new LineBatch(factory);
        _commands = factory.CreateCommandList();
        _faceConstants = Own(factory.CreateConstantBuffer(new ModelViewProjection()));
        _lineConstants = Own(factory.CreateConstantBuffer(new LineConstants()));
        _skinConstants = Own(factory.CreateConstantBuffer(new SkinConstants()));
        _repeating = Own(factory.CreateSampler(TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Anisotropic, ComparisonFunction.Never));

        var lineVertex = Own(factory.CreateShader(ShaderStage.Vertex, MapShaders.LineVertex, VertexType.Unknown, []));
        var linePixel = Own(factory.CreateShader(ShaderStage.Pixel, MapShaders.LinePixel, VertexType.Unknown, []));
        var faceVertex = Own(factory.CreateShaderFromFile(ShaderStage.Vertex, "debug.vert", VertexType.PositionColor, []));
        var facePixel = Own(factory.CreateShaderFromFile(ShaderStage.Pixel, "debug.frag", VertexType.PositionColor, []));
        var skinVertex = Own(factory.CreateShader(ShaderStage.Vertex, MapShaders.SkinVertex, VertexType.PositionTextureNormalTangent, []));
        var skinPixel = Own(factory.CreateShader(ShaderStage.Pixel, MapShaders.SkinPixel, VertexType.PositionTextureNormalTangent, []));

        // The pictures are laid over the panel, so their own opacity has to come out right as well.
        var blend = Own(factory.CreateBlendState(true, Blend.SourceAlpha, Blend.InverseSourceAlpha, BlendOperation.Add,
            Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add));
        var opaque = Own(factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add));
        var flat = Own(factory.CreateDepthStencilState(false, false, ComparisonFunction.Always));
        var solid = Own(factory.CreateDepthStencilState(true, true, ComparisonFunction.LessEqual));
        var inFront = Own(factory.CreateDepthStencilState(true, false, ComparisonFunction.LessEqual));
        var reset = Own(factory.CreateDepthStencilState(true, true, ComparisonFunction.Always));
        var behind = Own(factory.CreateDepthStencilState(true, false, ComparisonFunction.Greater));
        var bothSides = Own(factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, false, false));
        var outside = Own(factory.CreateRasterizerState(CullMode.Back, FillMode.Solid, true, false, false, false));

        _lines = Pipeline(lineVertex, linePixel, blend, flat, bothSides);
        _spatialLines = Pipeline(lineVertex, linePixel, blend, inFront, bothSides);
        _hiddenLines = Pipeline(lineVertex, linePixel, blend, behind, bothSides);
        _faces = Pipeline(faceVertex, facePixel, opaque, solid, outside);
        _skins = Pipeline(skinVertex, skinPixel, opaque, solid, outside);
        _tint = Pipeline(faceVertex, facePixel, blend, inFront, outside);
        _veiled = Pipeline(faceVertex, facePixel, blend, reset, bothSides);
    }

    private Palette Palette => _palette;

    /// <summary>How many views were really drawn and how many chunks copied. For measuring.</summary>
    public (int Views, int Chunks) Work => (_drawn, _geometry.Uploads);

    /// <summary>The images on the graphics card. For tests.</summary>
    internal MaterialTextures Textures => _textures;

    private int _drawn;

    /// <summary>Draws what belongs to all views: the level and what stands out in it. Call it once per frame, first.</summary>
    /// <param name="scene">What to draw.</param>
    /// <param name="palette">The colours of this frame.</param>
    /// <param name="selected">The person's own selection.</param>
    /// <param name="others">What everybody else has selected.</param>
    /// <param name="hovered">What a click would take.</param>
    /// <param name="edited">In Edit mode: the block that is edited, with what is picked and what a click would pick.</param>
    /// <param name="piece">The piece of something living that the person has picked.</param>
    /// <param name="inside">The group that the person is inside of. Everything else fades.</param>
    public void Update(MapScene scene, Palette palette, IReadOnlyCollection<StableId> selected, IReadOnlyCollection<StableId> others, StableId hovered,
        (SceneObject Block, LevelSelection Picked, IReadOnlyList<SolidElement> Hovered)? edited = null, (StableId Thing, PieceName Name)? piece = null, StableId inside = default)
    {
        if (edited != null)
        {
            selected = [];
        }

        _palette = palette;
        _geometry.Update(scene, palette);
        var key = $"{palette.Version}|{scene.MaterialVersion}|{string.Join(',', selected)}|{string.Join(',', others)}|{hovered}|{piece}|{inside}{(edited is { } now ? $"|{now.Block.Id}:{string.Join(',', now.Picked.Picked)}|{now.Picked.Editing}|{string.Join(',', now.Hovered)}" : "")}";
        if (scene.Version == _sceneVersion && key == _highlightsOf)
        {
            return;
        }

        (_sceneVersion, _highlightsOf) = (scene.Version, key);
        _highlightVersion++;
        _highlights.Clear();
        _outlines.Clear();
        _boxes.Clear();
        _outlineDepth = 0;
        (_isEditing, _inside) = (edited != null, inside);
        if (edited is { } edit)
        {
            _block.Clear();
            _blockSkins.Clear();
            _geometry.Add(_block, _blockSkins, scene, palette, edit.Block);
            _block.Upload();
            _blockSkins.Upload();
            _blockOf = default;
            AddElements(edit.Block, edit.Picked.Picked.ToHashSet(), edit.Hovered);
        }
        else if (!inside.IsNone && _blockOf != (scene.Version, scene.MaterialVersion, palette.Version, inside))
        {
            // Not again for every other thing under the mouse: it can be a tree with thousands of pieces.
            _blockOf = (scene.Version, scene.MaterialVersion, palette.Version, inside);
            _block.Clear();
            _blockSkins.Clear();
            var group = new HashSet<StableId> { inside };
            foreach (var item in scene.Objects.Where(item => item is { HasGeometry: true, IsHidden: false } && scene.IsIn(item, group)))
            {
                _geometry.Add(_block, _blockSkins, scene, palette, item);
            }

            _block.Upload();
            _blockSkins.Upload();
        }

        var (mine, theirs) = (selected.ToHashSet(), others.ToHashSet());
        var pieces = scene.Objects.Where(item => item.Kind == LevelObjectKind.Piece && mine.Contains(item.Id)).Select(item => (item.Group, item.Piece)).ToList();
        if (piece is { } picked)
        {
            pieces.Add(picked);
        }

        AddOutlines(scene, mine, theirs);
        var pointed = hovered.IsNone ? [] : new HashSet<StableId> { hovered };
        foreach (var item in scene.Objects)
        {
            if (!item.HasGeometry || item.IsHidden)
            {
                continue;
            }

            var isMine = mine.Count > 0 && scene.IsIn(item, mine);
            var isPointed = pointed.Count > 0 && scene.IsIn(item, pointed);
            var isAlive = item.Kind is LevelObjectKind.Living or LevelObjectKind.Piece;
            foreach (var (thing, name) in isAlive ? pieces : [])
            {
                if (thing == item.Id || thing == item.Group)
                {
                    AddPiece(item, scene.Document!.Growths.Of(thing), name);
                }
            }

            if (isMine && isAlive)
            {
                continue; // It has an outline, or was one of the pieces.
            }

            if (!isMine && !isAlive && theirs.Count > 0 && scene.IsIn(item, theirs))
            {
                LevelGeometry.AddLines(_highlights, item, Palette.Other, 1.3f);
            }

            if (isMine || isPointed)
            {
                LevelGeometry.AddLines(_highlights, item, isMine ? Palette.Accent : Palette.Hovered, isMine ? 1.7f : 1.2f);
            }

            if (isMine)
            {
                var tint = new Vector4(Palette.Rgb(Palette.Accent), 0.16f);
                foreach (var face in item.Faces)
                {
                    LevelGeometry.AddFace(_highlights, item, face, tint);
                }
            }
        }

        _highlights.Upload();
        _outlines.Upload();
        _boxes.Upload();
    }

    // The accent colour on every edge would hide a tree with thousands of them. So something living gets a line around what can be
    // seen of it, and a box. The line is drawn as all edges, wide and behind the whole thing: what is left to see is around it.
    private void AddOutlines(MapScene scene, HashSet<StableId> mine, HashSet<StableId> theirs)
    {
        if (mine.Count == 0 && theirs.Count == 0)
        {
            return;
        }

        foreach (var group in scene.Objects.Where(item => item is { HasGeometry: true, IsHidden: false, Kind: LevelObjectKind.Living or LevelObjectKind.Piece })
                     .GroupBy(item => item.Kind == LevelObjectKind.Living ? item.Id : item.Group))
        {
            LevelBounds? box = null;
            var color = 0u;
            foreach (var item in group)
            {
                // A piece that is selected itself is shown as a piece.
                if (item.Kind == LevelObjectKind.Piece && mine.Contains(item.Id))
                {
                    continue;
                }

                var isMine = scene.IsIn(item, mine);
                if (!isMine && !scene.IsIn(item, theirs))
                {
                    continue;
                }

                color = isMine ? Palette.Accent : Palette.Other;
                box = LevelBounds.Union(box, item.Bounds);
                LevelGeometry.AddLines(_outlines, item, color, isMine ? 4 : 3);
                foreach (var face in item.Faces)
                {
                    LevelGeometry.AddFace(_outlines, item, face, Vector4.Zero); // Only for the depth, in the flat views.
                }
            }

            if (box is { } around)
            {
                _outlineDepth = Math.Max(_outlineDepth, around.Size.Length() + 0.1f);
                var corners = around.Corners().ToArray();
                for (var i = 0; i < corners.Length; i++)
                {
                    foreach (var axis in (int[])[1, 2, 4])
                    {
                        if ((i & axis) == 0)
                        {
                            _boxes.Line(corners[i], corners[i | axis], color, 1.2f);
                        }
                    }
                }
            }
        }
    }

    // The piece in the colour of the selection, and what is on it a little weaker.
    private void AddPiece(SceneObject item, Growth growth, PieceName name)
    {
        const byte own = 2, on = 1;
        var looks = new byte[item.Points.Length];
        var parts = item.Parts.Count > 0 ? item.Parts : [(0, item.Piece.Path)];
        for (var i = 0; i < parts.Count; i++)
        {
            var part = new PieceName(parts[i].Name);
            var look = part == name || (part.IsOn(name) && growth.PieceOf(part.Path) == name) ? own
                : part.IsOn(name) || item.Piece.IsOn(name) ? on
                : item.Piece == name ? own : (byte)0; // Something in a prefab that has taken the place of the piece.
            looks.AsSpan(parts[i].First, (i + 1 < parts.Count ? parts[i + 1].First : looks.Length) - parts[i].First).Fill(look);
        }

        var weak = Palette.Between(Palette.Accent, Palette.Wire);
        foreach (var (from, to) in item.Edges)
        {
            if (looks[from] != 0)
            {
                _highlights.Line(item.Points[from], item.Points[to], looks[from] == own ? Palette.Accent : weak, looks[from] == own ? 1.7f : 1.1f);
            }
        }

        foreach (var face in item.Faces)
        {
            if (looks[face.Corners[0]] is not 0 and var look)
            {
                LevelGeometry.AddFace(_highlights, item, face, new Vector4(Palette.Rgb(Palette.Accent), look == own ? 0.3f : 0.1f));
            }
        }
    }

    // Corners have a size on the screen and not in the level, so they are drawn over the picture.
    private void AddElements(SceneObject block, HashSet<SolidElement> picked, IReadOnlyList<SolidElement> hovered)
    {
        foreach (var edge in block.Edges)
        {
            var element = ElementPicker.EdgeOf(block, edge);
            if (Look(element) is var (color, width))
            {
                _highlights.Line(block.Points[edge.From], block.Points[edge.To], color, width);
            }
        }

        for (var i = 0; i < block.Faces.Length; i++)
        {
            if (Look(ElementPicker.FaceOf(block, i)) is not var (color, width))
            {
                continue;
            }

            var face = block.Faces[i];
            LevelGeometry.AddFace(_highlights, block, face, new Vector4(Palette.Rgb(color), 0.3f));
            // Not along the bridge to a hole, which is no edge.
            var corners = face.Corners.ToHashSet();
            foreach (var edge in block.Edges.Where(edge => corners.Contains(edge.From) && corners.Contains(edge.To)))
            {
                _highlights.Line(block.Points[edge.From], block.Points[edge.To], color, width);
            }
        }

        return;

        (uint Color, float Width)? Look(SolidElement element)
        {
            return picked.Contains(element) ? (Palette.Accent, 2.2f) : hovered.Contains(element) ? (Palette.Hovered, 1.8f) : null;
        }
    }

    /// <summary>One view as a picture with a transparent background (flat views) or a finished one (3D).</summary>
    /// <param name="view">Which part of the level.</param>
    /// <param name="scale">Pixels per point.</param>
    /// <param name="gridSize">For the ground in the 3D view.</param>
    public TextureView Draw(MapView view, Vector2 scale, float gridSize)
    {
        var width = Math.Max((int)MathF.Round(view.Size.X * scale.X), 1);
        var height = Math.Max((int)MathF.Round(view.Size.Y * scale.Y), 1);
        if (!_targets.TryGetValue(view.Kind, out var target))
        {
            var size = Describe(width, height);
            _targets[view.Kind] = target = new Target(_factory.CreateSwapchain(size)) { Size = (width, height) };
        }

        if (target.Size != (width, height))
        {
            target.Picture.Modify(Describe(width, height));
            target.Size = (width, height);
            target.Shows = default;
        }

        // Colours and images of materials come from files, so they can change while the level stays the same.
        var shows = (view.Camera, view.Size, _sceneVersion, _highlightVersion, Palette.Version, _geometry.Uploads, _textures.Version, gridSize);
        if (target.Shows == shows)
        {
            return target.Picture.TextureView;
        }

        target.Shows = shows;
        _drawn++;
        if (!view.IsFlat)
        {
            UpdateGround(view, gridSize);
        }

        _commands.Clear();
        Record(view, target.Picture, new Viewport(0, 0, width, height), scale.Y);
        _commands.Begin("Map: back to the window", null);
        _commands.SetRenderTarget(null, null);
        _commands.End();
        _commands.Submit();
        target.Picture.Present();
        return target.Picture.TextureView;
    }

    public void Dispose()
    {
        foreach (var target in _targets.Values)
        {
            target.Picture.Dispose();
        }

        _geometry.Dispose();
        _block.Dispose();
        _blockSkins.Dispose();
        _veil.Dispose();
        _outlines.Dispose();
        _boxes.Dispose();
        _grid.Dispose();
        _highlights.Dispose();
        foreach (var resource in Enumerable.Reverse(_owned))
        {
            resource.Dispose();
        }
    }

    private void Record(MapView view, ISwapChain picture, Viewport viewport, float scale)
    {
        var background = view.IsFlat ? new Color4(0, 0, 0, 0) : new Color4(Palette.Rgb(Palette.Pane), 1);
        _commands.Begin("Map: clear", null);
        _commands.SetRenderTarget(picture.TextureView, picture.DepthStencilView);
        _commands.ClearRenderTarget(picture.TextureView, background);
        _commands.ClearDepthStencil(picture.DepthStencilView, 1, 0);
        _commands.End();

        var constants = new LineConstants
        {
            View = view.ViewMatrix(),
            Projection = view.ProjectionMatrix(),
            Screen = new Vector4(viewport.Width, viewport.Height, scale * 1.15f, view.IsFlat ? 0 : 0.055f)
        };
        var isInside = !_isEditing && !_inside.IsNone;
        if (view.IsFlat)
        {
            Lines("Map: level", _lines, _isEditing ? FadedLines : isInside ? OutsideLines : 0.85f, 0, _geometry.Batches);
            if (_isEditing || isInside)
            {
                Lines("Map: edited block", _lines, 1, 0, [_block]);
            }

            if (_isEditing)
            {
                Faces("Map: picked faces", _tint, [_highlights]);
            }

            if (_outlines.LineCorners > 0)
            {
                Faces("Map: in front of the outlines", _veiled, [_outlines]);
                Lines("Map: outlines", _spatialLines, 1, 0, [_outlines], push: _outlineDepth);
            }

            Lines("Map: highlights", _lines, 1, 0, [_highlights]);
            return;
        }

        Faces("Map: faces", _faces, _geometry.Batches);
        Skins("Map: images", _geometry.Skins);
        Lines("Map: ground", _spatialLines, 0.6f, 0, [_grid], _gridStep * 60);
        Lines("Map: edges", _spatialLines, 0.32f, Pull, _geometry.Batches, fadesShort: true);
        if (_isEditing || isInside)
        {
            // Over everything so far, and as if it were far away: the block is seen through whatever is in front of it.
            DrawVeil(view, isInside ? OutsideVeil : Veil);
            Faces("Map: rest of the level", _veiled, [_veil]);
            Faces("Map: edited block", _faces, [_block]);
            Skins("Map: images of the block", [_blockSkins]);
            Lines("Map: edges of the block", _spatialLines, 0.8f, Pull, [_block]);
        }

        Lines("Map: outlines", _spatialLines, 1, 0, [_outlines], push: _outlineDepth);
        Lines("Map: boxes", _spatialLines, 0.8f, 0, [_boxes]);
        Lines("Map: hidden boxes", _hiddenLines, 0.22f, 0, [_boxes]);
        Faces("Map: selected faces", _tint, [_highlights]);
        Lines("Map: hidden highlights", _hiddenLines, 0.22f, Pull, [_highlights]);
        Lines("Map: highlights", _spatialLines, 1, Pull * 1.5f, [_highlights]);
        return;

        void Lines(string name, IPipeline pipeline, float opacity, float pull, IEnumerable<LineBatch> batches, float fade = 0, float push = 0, bool fadesShort = false)
        {
            constants.Style = new Vector4(opacity, pull, fade, push);
            constants.Short = fadesShort ? ShortLines : Vector4.Zero;
            Begin(name, pipeline);
            _commands.SetConstantBuffer(_lineConstants, 0);
            _commands.UpdateConstantBuffer(_lineConstants, in constants);
            foreach (var batch in batches)
            {
                batch.DrawLines(_commands);
            }

            _commands.End();
        }

        void Faces(string name, IPipeline pipeline, IEnumerable<LineBatch> batches)
        {
            var matrices = new ModelViewProjection(Matrix.Identity, constants.View, constants.Projection);
            Begin(name, pipeline);
            _commands.SetConstantBuffer(_faceConstants, 0);
            _commands.UpdateConstantBuffer(_faceConstants, in matrices);
            foreach (var batch in batches)
            {
                batch.DrawTriangles(_commands);
            }

            _commands.End();
        }

        void Skins(string name, IEnumerable<SkinBatch> batches)
        {
            if (_geometry.SkinMaterials.Count == 0)
            {
                return;
            }

            Begin(name, _skins);
            _commands.SetConstantBuffer(_skinConstants, 0);
            _commands.SetSampler(_repeating, 0);
            var all = batches.ToList();
            foreach (var material in _geometry.SkinMaterials)
            {
                var (image, tint) = _textures.Of(material);
                _commands.UpdateConstantBuffer(_skinConstants, new SkinConstants
                {
                    Matrices = new ModelViewProjection(Matrix.Identity, constants.View, constants.Projection),
                    Tint = tint,
                    Light = Palette.Light,
                    Shades = Palette.Shades
                });
                _commands.SetTexture(image, 0);
                foreach (var batch in all)
                {
                    batch.Draw(_commands, material);
                }
            }

            _commands.End();
        }

        void Begin(string name, IPipeline pipeline)
        {
            _commands.Begin(name, pipeline);
            _commands.SetRenderTarget(picture.TextureView, picture.DepthStencilView);
            _commands.SetViewport(viewport);
        }
    }

    // A sheet in the colour of the background, as large as the view and close to the end of what can be seen.
    private void DrawVeil(MapView view, float opacity)
    {
        var (width, height) = (view.Size.X, view.Size.Y);
        Vector3[] corners = [Far(-1, -1), Far(width + 1, -1), Far(width + 1, height + 1), Far(-1, height + 1)];
        var color = new Vector4(Palette.Rgb(Palette.Pane), opacity);
        _veil.Clear();
        _veil.Triangle(corners[0], corners[1], corners[2], color);
        _veil.Triangle(corners[0], corners[2], corners[3], color);
        _veil.Upload();

        Vector3 Far(float x, float y)
        {
            var ray = view.RayAt(new Vector2(x, y));
            return ray.At(MapView.Reach(view.Camera) * 0.9f / Vector3.Dot(ray.Direction, view.Forward));
        }
    }

    // Lines on the ground around the place the camera looks at. They fade with the distance, so the end is never seen.
    private void UpdateGround(MapView view, float gridSize)
    {
        var height = Math.Max(Math.Abs(view.Camera.Position.Y), Vector3.Distance(view.Camera.Position, view.Camera.Target) * 0.35f);
        var step = Math.Max(gridSize, 1 / 32f);
        while (step < height / 14)
        {
            step *= 2;
        }

        const int reach = 64, part = 8;
        var at = ((int)MathF.Round(view.Camera.Position.X / (step * part)), (int)MathF.Round(view.Camera.Position.Z / (step * part)));
        if (at == _gridAt && step == _gridStep && Palette.Version == _gridPalette)
        {
            return;
        }

        (_gridAt, _gridStep, _gridPalette) = (at, step, Palette.Version);
        var center = new Vector3(at.Item1, 0, at.Item2) * (step * part);
        _grid.Clear();
        for (var i = -reach; i <= reach; i++)
        {
            // Every line in pieces, because the fading is calculated at the ends of a piece.
            for (var j = -reach; j < reach; j += part)
            {
                Piece(new Vector3(i, 0, j), new Vector3(i, 0, j + part), center.X + i * step, Palette.AxisZ);
                Piece(new Vector3(j, 0, i), new Vector3(j + part, 0, i), center.Z + i * step, Palette.AxisX);
            }

            continue;

            void Piece(Vector3 from, Vector3 to, float position, uint axis)
            {
                var isAxis = Math.Abs(position) < step * 0.01f;
                var isMajor = Math.Abs(position / (step * part) - MathF.Round(position / (step * part))) < 0.01f;
                _grid.Line(center + from * step, center + to * step, isAxis ? axis : isMajor ? Palette.GroundMajor : Palette.GroundMinor, isAxis ? 1.4f : 1);
            }
        }

        _grid.Upload();
    }

    private IPipeline Pipeline(Shader vertex, Shader pixel, IBlendState blend, IDepthStencilState depth, IRasterizerState raster)
    {
        return Own(_factory.CreatePipeline(vertex, pixel, vertex.InputLayout, blend, depth, raster, new Viewport(0, 0, 1, 1),
            PrimitiveTopology.TriangleList));
    }

    private T Own<T>(T resource) where T : IDisposable
    {
        _owned.Add(resource);
        return resource;
    }

    private static SwapChainDescriptor Describe(int width, int height)
    {
        return new SwapChainDescriptor(width, height, true, false, SwapEffect.Discard);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LineConstants
    {
        public Matrix View;
        public Matrix Projection;
        public Vector4 Screen;
        public Vector4 Style;
        public Vector4 Short;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SkinConstants
    {
        public ModelViewProjection Matrices;
        public Vector4 Tint;
        public Vector4 Light;
        public Vector4 Shades;
    }

    private sealed class Target(ISwapChain picture)
    {
        public ISwapChain Picture => picture;

        public (int, int) Size
        {
            get;
            set;
        }

        /// <summary>What was drawn last time. When it is the same again there is nothing to do.</summary>
        public (LevelCamera, Vector2, int, int, int, int, int, float) Shows
        {
            get;
            set;
        }
    }
}
