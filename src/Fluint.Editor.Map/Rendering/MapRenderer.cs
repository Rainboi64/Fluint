//
// MapRenderer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Others;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Draws the level into one picture per view. The panels and the grid of the flat views are drawn around it with ImGui.</summary>
/// <remarks>
///     A view is only drawn again when something in it changed. An editor waits for its user most of the time, and a laptop
///     should stay cool meanwhile.
///     <para>
///         What the level itself looks like is decided by an <see cref="IViewLook" />, another one for every view if somebody wants that.
///         Everything that is over it, such as the selection, is drawn here and the same way for all of them. In a finished picture there is
///         nothing over it: see <see cref="ViewLookAttribute.IsFinished" />.
///     </para>
/// </remarks>
internal sealed class MapRenderer : IDisposable
{
    private const float Pull = 0.0015f;

    // A view that was not drawn for so many frames is closed or behind another tab, and its pictures take a lot of memory.
    private const int Forgotten = 600;

    // How much of the rest of the level is left in Edit mode in a flat view, and what is laid over it in 3D.
    private const float Faded = 0.26f, Veil = 0.78f;

    // The same while the person is inside of a group. What is outside can still be clicked, so it fades less.
    private const float OutsideFaded = 0.41f, OutsideVeil = 0.55f;

    // Many lines close together become a grey spot. So from the first distance on, in metres, those that are short on the screen
    // fade, fully from the second one on. See LineFading for what is short.
    private static readonly Vector2 FarAway = new(20, 60);

    private readonly ICommandList _commands;
    private readonly IConstantBuffer _faceConstants;
    private readonly IGraphicsFactory _factory;
    private readonly BlockBatch _block;
    private readonly ConditionalWeakTable<IViewLook, LookNumber> _numbers = [];
    private readonly HashSet<int> _broken = [];
    private readonly LevelLight _light;
    private readonly IConstantBuffer _frameConstants;
    private readonly IConstantBuffer _handConstants;
    private readonly IConstantBuffer _scriptConstants;
    private readonly LookPipelines _lookPipelines;
    private readonly ISampler _clamped;
    private readonly LevelGeometry _geometry;
    private readonly GhostBatch _ghosts;
    private readonly LineBatch _highlights;
    private readonly IConstantBuffer _lineConstants;
    private readonly ThingBatch _insideThings;
    private readonly ThingBatch _marks;
    private readonly ThingBatch _outlined;
    private readonly List<IDisposable> _owned = [];
    private readonly ISampler _repeating;
    private readonly IConstantBuffer _surfaceConstants;
    private readonly IConstantBuffer _thingConstants;
    private readonly Dictionary<string, Target> _targets = [];
    private readonly MaterialTextures _textures;
    private readonly LineBatch _boxes;
    private readonly IConstantBuffer _groundConstants;
    private readonly IPipeline _groundLines;

    // What lays the lines of the editor over a picture, what finishes a smooth picture, and what does both.
    private readonly IPipeline _laid, _copied, _joined;
    private readonly EditorPipelines _usual;
    private readonly IConstantBuffer _sectionConstants;
    private CutPipelines? _cut;
    private SectionMarks _sectionMarks = SectionMarks.None;
    private int _frame;
    private int _highlightVersion;
    private bool _isEditing;
    private StableId _inside;
    private (int Scene, int Materials, int Palette, StableId Inside) _blockOf;
    private string _highlightsOf = "";
    private float _outlineDepth;
    private Palette _palette;
    private MapScene? _scene;
    private int _lastNumber;
    private IReadOnlyList<ViewLookEntry>? _knownLooks;
    private int _sceneVersion = -1;
    private int _motions = -1;
    private int _texturesVersion;
    private readonly List<(SceneObject Item, int Place)> _insideMoving = [];

    public MapRenderer(IGraphicsFactory factory, IMaterialPalette materials, Palette palette, IMaterialImages? images = null, IMaterials? library = null, ILevelLights? lights = null, IMaterialScripts? scripts = null)
    {
        _palette = palette;
        _factory = factory;
        _textures = Own(new MaterialTextures(factory, materials, images, scripts));
        _geometry = new LevelGeometry(factory, materials, _textures, library);
        _ghosts = new GhostBatch(_geometry.Shapes, factory);
        _highlights = new LineBatch(factory);
        _block = new BlockBatch(factory);
        _insideThings = new ThingBatch(_geometry.Shapes, factory);
        _marks = new ThingBatch(_geometry.Shapes, factory, true);
        _outlined = new ThingBatch(_geometry.Shapes, factory, true);
        _boxes = new LineBatch(factory);
        _commands = factory.CreateCommandList();
        _faceConstants = Own(factory.CreateConstantBuffer(new FaceConstants()));
        _lineConstants = Own(factory.CreateConstantBuffer(new LineConstants()));
        _frameConstants = Own(factory.CreateConstantBuffer(new FrameConstants()));
        _handConstants = Own(factory.CreateConstantBuffer(new HandConstants()));
        _scriptConstants = Own(factory.CreateConstantBuffer(new ScriptConstants()));
        _sectionConstants = Own(factory.CreateConstantBuffer(new SectionConstants()));
        _lookPipelines = Own(new LookPipelines(factory) { ScriptFailed = Refused });
        _light = Own(new LevelLight(factory, _geometry, _lookPipelines, lights));
        _clamped = Own(factory.CreateSampler(TextureAddressMode.Clamp, TextureAddressMode.Clamp, Filter.Linear, ComparisonFunction.Never));
        _surfaceConstants = Own(factory.CreateConstantBuffer(new SurfaceConstants()));
        _thingConstants = Own(factory.CreateConstantBuffer(new ThingConstants()));
        _repeating = Own(factory.CreateSampler(TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Anisotropic, ComparisonFunction.Never));

        _usual = Create(false);
        _groundConstants = Own(factory.CreateConstantBuffer(new GroundConstants()));
        _groundLines = Pipeline(Own(factory.CreateShader(ShaderStage.Vertex, MapShaders.GroundVertex, VertexType.Unknown, [])), Own(factory.CreateShader(ShaderStage.Pixel, MapShaders.GroundPixel, VertexType.Unknown, [])),
            Own(factory.CreateBlendState(true, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add)),
            Own(factory.CreateDepthStencilState(true, false, ComparisonFunction.LessEqual)), Own(factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false)));
        var over = Own(factory.CreateBlendState(true, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add));
        (_laid, _copied, _joined) = (Whole(over, MapShaders.CopyPixel), Whole(null, MapShaders.CopyPixel), Whole(null, MapShaders.JoinPixel));

        IPipeline Whole(IBlendState? blend, string pixel)
        {
            return Pipeline(Own(factory.CreateShader(ShaderStage.Vertex, LookShaders.ScreenVertex, VertexType.Unknown, [])), Own(factory.CreateShader(ShaderStage.Pixel, pixel, VertexType.Unknown, [])),
                blend ?? Own(factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add)),
                Own(factory.CreateDepthStencilState(false, false, ComparisonFunction.Always)), Own(factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false)));
        }
    }

    private void Refused(string text, Exception exception)
    {
        ScriptFailed?.Invoke(_textures.Scripts.FirstOrDefault(script => script.Wanted.Shader.Text == text)?.Wanted.Path ?? "", exception);
    }

    // Made when a view is cut open for the first time. Most people never do that, and then none of it is there.
    private CutPipelines Cut => _cut ??= new CutPipelines(Own(new LookPipelines(_factory, true) { ScriptFailed = Refused }), Create(true), SectionFaces(MapShaders.SectionPixel, ComparisonFunction.Always, CullMode.None),
        SectionFaces(MapShaders.SectionDepthPixel, ComparisonFunction.LessEqual, CullMode.None));

    private IPipeline SectionFaces(string pixel, ComparisonFunction test, CullMode sides)
    {
        return Pipeline(Own(_factory.CreateShader(ShaderStage.Vertex, MapShaders.SectionVertex, VertexType.Unknown, [])), Own(_factory.CreateShader(ShaderStage.Pixel, pixel, VertexType.Unknown, [])),
            Own(_factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add)), Own(_factory.CreateDepthStencilState(true, true, test)),
            Own(_factory.CreateRasterizerState(sides, FillMode.Solid, true, false, true, false)));
    }

    private EditorPipelines Create(bool isCut)
    {
        var factory = _factory;
        var start = isCut ? MapShaders.Cut : "";
        var lineVertex = Own(factory.CreateShader(ShaderStage.Vertex, start + MapShaders.LineVertex, VertexType.Unknown, []));
        var linePixel = Own(factory.CreateShader(ShaderStage.Pixel, start + MapShaders.LinePixel, VertexType.Unknown, []));
        var faceVertex = Own(isCut ? factory.CreateShader(ShaderStage.Vertex, MapShaders.CutTriangleVertex, VertexType.PositionColor, []) : factory.CreateShaderFromFile(ShaderStage.Vertex, "debug.vert", VertexType.PositionColor, []));
        var facePixel = Own(isCut ? factory.CreateShader(ShaderStage.Pixel, MapShaders.CutTrianglePixel, VertexType.PositionColor, []) : factory.CreateShaderFromFile(ShaderStage.Pixel, "debug.frag", VertexType.PositionColor, []));

        var boxFaces = Own(factory.CreateShader(ShaderStage.Vertex, start + MapShaders.BoxFaceVertex, VertexType.Unknown, []));
        var otherFaces = Own(factory.CreateShader(ShaderStage.Vertex, start + MapShaders.TriangleFaceVertex, VertexType.Unknown, []));
        var thingPixel = Own(factory.CreateShader(ShaderStage.Pixel, start + MapShaders.ThingPixel, VertexType.Unknown, []));
        var boxLines = Own(factory.CreateShader(ShaderStage.Vertex, start + MapShaders.BoxLineVertex, VertexType.Unknown, []));
        var otherLines = Own(factory.CreateShader(ShaderStage.Vertex, start + MapShaders.EdgeLineVertex, VertexType.Unknown, []));

        // The pictures are laid over the panel, so their own opacity has to come out right as well.
        var blend = Own(factory.CreateBlendState(true, Blend.SourceAlpha, Blend.InverseSourceAlpha, BlendOperation.Add,
            Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add));
        // Lines come into a picture of their own first, where the strongest wins. So where two meet or lie on each other nothing gets stronger.
        var most = Own(factory.CreateBlendState(true, Blend.One, Blend.One, BlendOperation.Max, Blend.One, Blend.One, BlendOperation.Max));
        var flat = Own(factory.CreateDepthStencilState(false, false, ComparisonFunction.Always));
        var inFront = Own(factory.CreateDepthStencilState(true, false, ComparisonFunction.LessEqual));
        var reset = Own(factory.CreateDepthStencilState(true, true, ComparisonFunction.Always));
        var behind = Own(factory.CreateDepthStencilState(true, false, ComparisonFunction.Greater));
        var bothSides = Own(factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false));
        var outside = Own(factory.CreateRasterizerState(CullMode.Back, FillMode.Solid, true, false, true, false));
        return new EditorPipelines(Lines(flat), Lines(inFront), Lines(behind), Faces(blend, inFront, outside), Faces(blend, reset, bothSides), Pipeline(faceVertex, facePixel, blend, flat, bothSides));

        PipelineSet Lines(IDepthStencilState depth)
        {
            return new PipelineSet(Pipeline(lineVertex, linePixel, most, depth, bothSides), Pipeline(boxLines, linePixel, most, depth, bothSides), Pipeline(otherLines, linePixel, most, depth, bothSides));
        }

        PipelineSet Faces(IBlendState mixing, IDepthStencilState depth, IRasterizerState sides)
        {
            return new PipelineSet(Pipeline(faceVertex, facePixel, mixing, depth, sides), Pipeline(boxFaces, thingPixel, mixing, depth, sides), Pipeline(otherFaces, thingPixel, mixing, depth, sides));
        }
    }

    private Palette Palette => _palette;

    /// <summary>How many views were really drawn and how many chunks copied. For measuring.</summary>
    public (int Views, int Chunks) Work => (_drawn, _geometry.Uploads);

    /// <summary>The copies and living things on the graphics card. For measuring and tests.</summary>
    internal LevelGeometry Geometry => _geometry;

    /// <summary>The sun, its shadows and the lamps. For measuring and tests.</summary>
    internal LevelLight Light => _light;

    /// <summary>What of them is drawn once more because it is selected or pointed at. For tests.</summary>
    internal ThingBatch Marks => _marks;

    /// <summary>All looks that a view can have. Without any, all views show <see cref="ViewLooks.Plain" />.</summary>
    public Func<IReadOnlyList<ViewLookEntry>> Looks
    {
        get;
        init;
    } = () => [];

    /// <summary>Hears about a look that cannot be drawn, once, and what is wrong with it.</summary>
    public Action<ViewLookEntry, Exception>? Failed
    {
        get;
        init;
    }

    /// <summary>Hears about a script of a material that the graphics card refuses, although nothing is wrong with the script itself: its path, and why.</summary>
    public Action<string, Exception>? ScriptFailed
    {
        get;
        init;
    }

    /// <summary>What the passes of looks are drawn with. For tests.</summary>
    internal LookPipelines LookPipelines => _lookPipelines;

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
        _frame++;
        foreach (var (id, target) in _targets.Where(pair => _frame - pair.Value.DrawnAt > Forgotten).ToList())
        {
            _targets.Remove(id);
            target.Dispose();
        }

        if (edited != null)
        {
            selected = [];
        }

        (_palette, _scene) = (palette, scene);
        FollowLooks();
        _geometry.Update(scene, palette);
        _light.Update(scene);
        if (_textures.Version != _texturesVersion)
        {
            _texturesVersion = _textures.Version;
            _lookPipelines.Notice();
            _cut?.Looks.Notice();
        }

        _lookPipelines.Follow(_textures.Scripts.SelectMany(script => script.Versions));
        _cut?.Looks.Follow(_textures.Scripts.SelectMany(script => script.Versions));
        var key = $"{palette.Version}|{scene.MaterialVersion}|{string.Join(',', selected)}|{string.Join(',', others)}|{hovered}|{piece}|{inside}{(edited is { } now ? $"|{now.Block.Id}:{string.Join(',', now.Picked.Picked)}|{now.Picked.Editing}|{string.Join(',', now.Hovered)}" : "")}";
        if (scene.Version == _sceneVersion && key == _highlightsOf)
        {
            if (scene.Motions == _motions)
            {
                return;
            }

            FollowInside(scene, palette);
            if (selected.Count == 0 && others.Count == 0 && hovered.IsNone && piece == null && edited == null)
            {
                _motions = scene.Motions;
                return; // Nothing stands out that could have moved.
            }
        }

        (_sceneVersion, _highlightsOf, _motions) = (scene.Version, key, scene.Motions);
        _highlightVersion++;
        _highlights.Clear();
        _marks.Clear();
        _outlined.Clear();
        _boxes.Clear();
        _outlineDepth = 0;
        (_isEditing, _inside) = (edited != null, inside);
        if (edited != null || inside.IsNone)
        {
            _insideThings.Clear();
            _insideMoving.Clear();
            _blockOf = default;
        }

        if (edited is { } edit)
        {
            _block.Clear();
            _geometry.Add(_block, scene, palette, edit.Block, 1);
            _block.Upload();
            AddElements(edit.Block, edit.Picked.Picked.ToHashSet(), edit.Hovered);
        }
        else if (!inside.IsNone && _blockOf != (scene.Version, scene.MaterialVersion, palette.Version, inside))
        {
            // Not again for every other thing under the mouse: it can be a tree with thousands of pieces.
            _blockOf = (scene.Version, scene.MaterialVersion, palette.Version, inside);
            _block.Clear();
            _insideThings.Clear();
            _insideMoving.Clear();
            var number = 0;
            var group = new HashSet<StableId> { inside };
            foreach (var item in scene.Shown.Where(item => item is { HasGeometry: true, IsHidden: false } && scene.IsIn(item, group)))
            {
                if (LevelGeometry.ThingOf(item, palette) is { } thing)
                {
                    _insideMoving.Add((item, _insideThings.Add(thing)));
                    continue;
                }

                _geometry.Add(_block, scene, palette, item, ++number);
            }

            _block.Upload();
        }

        var (mine, theirs) = (selected.ToHashSet(), others.ToHashSet());
        var pieces = scene.Objects.Where(item => item.Kind == LevelObjectKind.Piece && mine.Contains(item.Id)).Select(item => (item.Group, item.Piece)).ToList();
        if (piece is { } picked)
        {
            pieces.Add(picked);
        }

        AddOutlines(scene, mine, theirs);
        var pointed = hovered.IsNone ? [] : new HashSet<StableId> { hovered };
        _sectionMarks = new SectionMarks(_highlightVersion, mine, pointed, edited is { } block ? [block.Block.Id] : inside.IsNone ? [] : [inside]);
        foreach (var item in scene.Shown)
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
                AddMark(item, Palette.Other, 1.3f, Vector4.Zero);
            }

            if (isMine || isPointed)
            {
                AddMark(item, isMine ? Palette.Accent : Palette.Hovered, isMine ? 1.7f : 1.2f, isMine ? new Vector4(Palette.Rgb(Palette.Accent), 0.16f) : Vector4.Zero);
            }
        }

        _highlights.Upload();
        _boxes.Upload();
        _geometry.Shapes.Upload();
        _insideThings.Upload();
        _marks.Upload();
        _outlined.Upload();
    }

    /// <summary>What is not in the level yet and drawn over it. Call it once per frame, after <see cref="Update" />.</summary>
    /// <param name="ghosts">All of them.</param>
    /// <param name="version">Another one when they are others.</param>
    public void Show(IReadOnlyList<Ghost> ghosts, int version)
    {
        if (_ghosts.Update(ghosts, version))
        {
            _highlightVersion++;
        }
    }

    // What a machine moves inside of the group that somebody works in.
    private void FollowInside(MapScene scene, Palette palette)
    {
        if (_insideMoving.Count == 0)
        {
            return;
        }

        var moving = scene.Moving.ToHashSet();
        foreach (var (item, place) in _insideMoving.Where(one => moving.Contains(one.Item)))
        {
            _insideThings.Set(place, LevelGeometry.ThingOf(item, palette)!.Value);
        }

        _insideThings.Upload();
    }

    // The lines of an object in a colour, and its faces tinted when that colour can be seen at all.
    private void AddMark(SceneObject item, uint line, float width, Vector4 tint)
    {
        // It has to be calculated on the graphics card like the thing itself. Otherwise it would not be at exactly the same place.
        if (item.Shape is { } shape)
        {
            _marks.Add(new Thing(shape, item.Pose, line, width, ThingLook.Plain, tint));
            return;
        }

        LevelGeometry.AddLines(_highlights, item, line, width);
        foreach (var face in tint.W > 0 ? item.Faces : [])
        {
            LevelGeometry.AddFace(_highlights, item, face, tint);
        }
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
                if (item.Shape is { } shape)
                {
                    _outlined.Add(new Thing(shape, item.Pose, color, isMine ? 4 : 3, ThingLook.Plain, Vector4.Zero)); // The faces only for the depth, in the flat views.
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
        if (item.Shape is not { } shape)
        {
            // A changed piece that is a block of its own.
            if (LookOf(item.Piece) is not 0 and var look)
            {
                AddMark(item, ColorOf(look), WidthOf(look), TintOf(look));
            }

            return;
        }

        var looks = new byte[shape.Parts];
        for (var i = 0; i < looks.Length; i++)
        {
            looks[i] = LookOf(new PieceName(shape.NameOf(i)));
        }

        foreach (var look in (byte[])[own, on])
        {
            if (shape.Only(part => looks[part] == look) is { } lit)
            {
                _marks.Add(new Thing(lit, item.Pose, ColorOf(look), WidthOf(look), ThingLook.Plain, TintOf(look)));
            }
        }

        return;

        byte LookOf(PieceName part)
        {
            return part == name || (part.IsOn(name) && growth.PieceOf(part.Path) == name) ? own
                : part.IsOn(name) || item.Piece.IsOn(name) ? on
                : item.Piece == name ? own : (byte)0; // Something in a prefab that has taken the place of the piece.
        }

        uint ColorOf(byte look)
        {
            return look == own ? Palette.Accent : Palette.Between(Palette.Accent, Palette.Wire);
        }

        static float WidthOf(byte look)
        {
            return look == own ? 1.7f : 1.1f;
        }

        Vector4 TintOf(byte look)
        {
            return new Vector4(Palette.Rgb(Palette.Accent), look == own ? 0.3f : 0.1f);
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
    /// <param name="look">The name of an <see cref="IViewLook" />. One that is not there or does not work is replaced by <see cref="ViewLooks.Plain" />.</param>
    /// <param name="showsHidden">See <see cref="IViewFrame.ShowsHidden" />.</param>
    public TextureView Draw(MapView view, Vector2 scale, float gridSize, string look = ViewLooks.Plain, bool showsHidden = false)
    {
        var width = Math.Max((int)MathF.Round(view.Size.X * scale.X), 1);
        var height = Math.Max((int)MathF.Round(view.Size.Y * scale.Y), 1);
        if (!_targets.TryGetValue(view.Id, out var target))
        {
            _targets[view.Id] = target = new Target(_factory, Describe(width, height)) { Size = (width, height) };
        }

        target.DrawnAt = _frame;
        if (target.Size != (width, height))
        {
            target.Picture.Modify(Describe(width, height));
            target.DropDrawn();
            target.Size = (width, height);
            target.Shows = default;
            target.DropLooks();
        }

        var entry = Find(look);
        while (true)
        {
            var number = entry == null ? 0 : NumberOf(entry.Look);
            var isFinished = entry?.About.IsFinished == true;
            // Colours and images of materials come from files, so they can change while the level stays the same.
            // What is selected and how large the grid is cannot be seen in a finished picture.
            var shows = (view.Camera, view.Size, _sceneVersion, isFinished ? 0 : _highlightVersion, Palette.Version, _geometry.Changes, _textures.Version + _lookPipelines.Version + (_cut?.Looks.Version ?? 0), isFinished ? 0 : gridSize, number, view.Section, showsHidden);
            if (target.Shows == shows && !target.IsMoving)
            {
                return target.Picture.TextureView;
            }

            try
            {
                Draw(view, target, scale.Y, gridSize, entry, showsHidden);
                target.Shows = shows;
                return target.Picture.TextureView;
            }
            catch (Exception exception) when (entry != null)
            {
                // Whatever is wrong with it, the person has to be able to go on. It gets another chance when its module is replaced.
                _broken.Add(number);
                Failed?.Invoke(entry, exception);
                entry = null;
            }
        }
    }

    /// <summary>Whether the last picture of a view has faces that hide what is behind it.</summary>
    public bool IsCovering(string view)
    {
        return _targets.TryGetValue(view, out var target) && target.IsCovering;
    }

    private void Draw(MapView view, Target target, float scale, float gridSize, ViewLookEntry? look, bool showsHidden)
    {
        var pipelines = view.Section == null ? _lookPipelines : Cut.Looks;
        var isFinished = look?.About.IsFinished == true;
        var (width, height) = target.Size;
        var size = new Vector2(width, height);
        var time = (float)(Stopwatch.GetElapsedTime(_start).TotalSeconds % 3600);
        var frame = new ViewFrame(view, size, scale, false, time, Palette, isFinished, showsHidden, _geometry.Pieces > Crowd);
        Ask(frame);
        ViewFrame? closer = null;
        if (!isFinished && (_isEditing || !_inside.IsNone))
        {
            closer = new ViewFrame(view, size, scale, true, time, Palette, false, showsHidden);
            Ask(closer);
        }

        // First everything that can fail because of the look. Until here nothing has been drawn.
        var all = frame.Steps.Concat(closer?.Steps ?? []).ToList();
        foreach (var step in all)
        {
            if (step.Pass is { Shader: not null } pass)
            {
                (pass is ScreenPass ? _lookPipelines : pipelines).Of(pass, isFinished);
                if (pass is FacePass && _geometry.Surfaces.Materials.Count > 0)
                {
                    pipelines.Of(pass, isFinished, true);
                }
            }
        }

        target.IsMoving = frame.IsMoving || closer?.IsMoving == true;
        target.IsCovering = all.Any(step => step.Pass is FacePass { Blend: LookBlend.Replace } pass && (pass.Into.Count == 0 || (isFinished && ViewFrame.IsInPicture(pass))));
        _drawn++;
        target.IsSmooth(_factory, frame.IsSmooth || closer?.IsSmooth == true);
        // Their pictures come first and on their own: the lists of what is seen are one for all.
        CutLight? open = null;
        if (view.Section is { } section && _scene != null)
        {
            target.Section ??= (new SectionBatch(_factory), new LightPictures());
            target.Section.Value.Batch.Update(_scene, _geometry, Palette, section, frame.SectionStyle, isFinished ? SectionMarks.None : _sectionMarks);
            open = new CutLight(section, target.Section.Value.Light, pipelines, target.Section.Value.Batch, Cut.Shadows, _sectionConstants);
        }
        else
        {
            target.DropSection();
        }

        LightInView? shadows = all.Any(step => step.Pass is { WithLight: true }) ? _light.DrawShadows(_commands, target.NearShadows, view, open) : null;
        _commands.Clear();
        Record(view, target, new Viewport(0, 0, width, height), scale, frame, closer, shadows, isFinished, time, gridSize);
        _commands.Begin("Map: back to the window", null);
        _commands.SetRenderTarget(null, null);
        _commands.End();
        _commands.Submit();
        target.Picture.Present();
        target.DropUnused(all);
        return;

        void Ask(ViewFrame wanted)
        {
            if (look == null)
            {
                PlainLook.Draw(wanted);
            }
            else
            {
                look.Look.Draw(wanted);
            }
        }
    }

    private readonly long _start = Stopwatch.GetTimestamp();

    private ViewLookEntry? Find(string name)
    {
        return Looks().FirstOrDefault(entry => entry.Name == name && !_broken.Contains(NumberOf(entry.Look)));
    }

    // A number and not the look itself is remembered, because a look that is kept would keep its whole old module in memory.
    private int NumberOf(IViewLook look)
    {
        return _numbers.GetValue(look, _ => new LookNumber(++_lastNumber)).Value;
    }

    private void FollowLooks()
    {
        var looks = Looks();
        if (_knownLooks != null && _knownLooks.Count == looks.Count && _knownLooks.Zip(looks).All(pair => ReferenceEquals(pair.First.Look, pair.Second.Look)))
        {
            return;
        }

        if (_knownLooks != null)
        {
            _lookPipelines.Clear();
            _cut?.Looks.Clear();
        }

        _knownLooks = looks;
    }

    public void Dispose()
    {
        foreach (var target in _targets.Values)
        {
            target.Dispose();
        }

        _insideThings.Dispose();
        _marks.Dispose();
        _outlined.Dispose();
        _geometry.Dispose();
        _block.Dispose();
        _boxes.Dispose();
        _ghosts.Dispose();
        _highlights.Dispose();
        foreach (var resource in Enumerable.Reverse(_owned))
        {
            resource.Dispose();
        }
    }

    private void Record(MapView view, Target target, Viewport viewport, float scale, ViewFrame frame, ViewFrame? closer, LightInView? light, bool isFinished, float time, float gridSize)
    {
        var picture = target.Drawn;
        var waiting = new List<Action>(); // lines of the editor, see Lines
        // In a view that is cut, everything of the level is drawn with shaders that leave out what is behind the plane.
        var pipelines = view.Section == null ? _lookPipelines : Cut.Looks;
        var editor = view.Section == null ? _usual : Cut.Editor;
        var plane = view.Section is { } section ? new Vector4(section.Normal, section.Distance) : default;
        var background = view.IsFlat ? new Color4(0, 0, 0, 0) : new Color4(Palette.Rgb(Palette.Pane), 1);
        _commands.Begin("Map: clear", null);
        _commands.SetRenderTarget(picture.TextureView, picture.DepthStencilView);
        _commands.ClearRenderTarget(picture.TextureView, background);
        _commands.ClearDepthStencil(picture.DepthStencilView, 1, 0);
        _commands.End();

        var (viewMatrix, projection, nearest, farthest) = Matrices(view);
        var constants = new LineConstants
        {
            View = viewMatrix,
            Projection = projection,
            Screen = new Vector4(viewport.Width, viewport.Height, scale * 1.15f, view.IsFlat ? 0 : 0.055f),
            Cut = plane
        };
        var steps = frame.Steps;
        var linePasses = steps.Select(step => step.Pass).OfType<LinePass>().ToList();
        var shortest = linePasses.All(pass => pass.Fading != null) ? linePasses.Select(pass => ShortFor(pass.Fading, pass.Width).Z * pass.Width).DefaultIfEmpty().Min() : 0;
        var cut = new ViewCut(view, new Vector4(FarAway.X, FarAway.Y, shortest * 1.15f, 0));
        var needsAll = steps.Any(step => step.Pass is FacePass { WithImages: false });
        _geometry.Things.Look(cut, _geometry.HasImage, steps.Any(step => step.Pass is FacePass { WithImages: true }), shortest > 0, needsAll,
            linePasses.Count > 0, isFinished);
        if (!isFinished)
        {
            _insideThings.Look(cut, _geometry.HasImage, closer != null, false, closer != null);
            _marks.Look(cut, _geometry.HasImage, true, false);
            _outlined.Look(cut, _geometry.HasImage, view.IsFlat, false);
            _ghosts.Things.Look(cut, _geometry.HasImage, true, false);
        }

        var cleared = new HashSet<LookTarget>();
        var isSmooth = picture != target.Picture;
        var hasDepth = false; // whether the depth buffer of the picture knows what is in front
        DrawAll();
        Finish();
        return;

        void DrawAll()
        {
            hasDepth = Run(steps, new Part(_geometry.BlocksIn(cut, isFinished).ToList(), _geometry.Things, _geometry.Surfaces));
            Section(frame.SectionStyle, false);
            if (isFinished)
            {
                return;
            }

            if (closer != null)
            {
                Ink();
                Weaken(_isEditing);
                cleared.Clear();
                hasDepth = Run(closer.Steps, new Part([_block], _insideThings));
                Section(closer.SectionStyle, true);
            }

            if (!_ghosts.IsEmpty)
            {
                if (hasDepth || !view.IsFlat)
                {
                    Faces("Map: faces being written", _usual.Tint, [_ghosts.Blocks], _ghosts.Things, true);
                }

                if (!view.IsFlat)
                {
                    Lines("Map: hidden lines being written", _usual.Hidden, 0.22f, Pull, [_ghosts.Blocks], _ghosts.Things);
                }

                Lines("Map: lines being written", view.IsFlat ? _usual.Lines : _usual.Spatial, 1, view.IsFlat ? 0 : Pull * 1.5f, [_ghosts.Blocks], _ghosts.Things);
            }

            if (target.Section is { } opened && view.Section is { } by && (view.IsFlat ? Vector3.Dot(view.Forward, by.Normal) < -1e-4f : by.To(view.Camera.Position) > 0))
            {
                Faces("Map: selected cut faces", new PipelineSet(_usual.Over, null!, null!), [opened.Batch.Marks]);
                Lines("Map: around selected cut faces", _usual.Lines, 1, 0, [opened.Batch.Marks]);
            }

            if (view.IsFlat)
            {
                if (_isEditing)
                {
                    Faces("Map: picked faces", editor.Tint, [_highlights]);
                }
                else if (hasDepth)
                {
                    Faces("Map: selected faces", editor.Tint, [_highlights], _marks);
                }

                if (_outlined.Count > 0)
                {
                    Ink();
                    Faces("Map: in front of the outlines", editor.Veiled, [], _outlined);
                    Lines("Map: outlines", editor.Spatial, 1, 0, [], _outlined, push: _outlineDepth);
                }

                Lines("Map: highlights", editor.Lines, 1, 0, [_highlights], _marks);
                return;
            }

            Lines("Map: outlines", editor.Spatial, 1, 0, [], _outlined, push: _outlineDepth);
            Lines("Map: boxes", editor.Spatial, 0.8f, 0, [_boxes]);
            Lines("Map: hidden boxes", editor.Hidden, 0.22f, 0, [_boxes]);
            Faces("Map: selected faces", editor.Tint, [_highlights], _marks);
            Lines("Map: hidden highlights", editor.Hidden, 0.22f, Pull, [_highlights], _marks);
            Lines("Map: highlights", editor.Spatial, 1, Pull * 1.5f, [_highlights], _marks);
        }

        // What the group or block is drawn over that the person is inside of: as if it were far away, so that it is seen through whatever is in front of it.
        void Weaken(bool isEditing)
        {
            if (!view.IsFlat)
            {
                DrawVeil(target.Veil, view, isEditing ? Veil : OutsideVeil);
                Faces("Map: rest of the level", _usual.Veiled, [target.Veil]);
                return;
            }

            Screen(new ScreenPass { Name = "rest of the level", Shader = "out_color = vec4(0.0, 0.0, 0.0, values[0].x);", Blend = LookPipelines.Weaken, Values = [new Vector4(isEditing ? Faded : OutsideFaded)] });
            _commands.Begin("Map: nothing in front of it", null);
            _commands.SetRenderTarget(picture.TextureView, picture.DepthStencilView);
            _commands.ClearDepthStencil(picture.DepthStencilView, 1, 0);
            _commands.End();
        }

        // Closes what the plane has cut open. Whoever sees a cut face has nothing before it, because that is what was cut away. From the other side only the
        // lines around it can be seen, and only where nothing is in front of them.
        void Section(SectionStyle style, bool onlyInside)
        {
            if (view.Section is not { } cutBy || target.Section is not { } made)
            {
                return;
            }

            var isFacing = view.IsFlat ? Vector3.Dot(view.Forward, cutBy.Normal) < -1e-4f : cutBy.To(view.Camera.Position) > 0;
            if (isFacing)
            {
                // The lines of a hatching double their distance when somebody goes away, so they are always about as far apart on the screen.
                var (across, along) = cutBy.Directions();
                var metres = view.IsFlat ? view.Camera.Zoom : 2 / projection.M22 / view.Size.Y * Math.Max(Vector3.Distance(view.Camera.Position, view.Camera.Target), 0.1f);
                var numbers = new SectionConstants
                {
                    View = constants.View, Projection = constants.Projection, Paper = style.Paper with { W = style.Material }, Ink = style.Ink with { W = style.Hatch },
                    Across = new Vector4(across, MathF.Pow(2, MathF.Round(MathF.Log2(metres * 9)))), Along = new Vector4(along, Math.Max(scale * 0.8f, 1))
                };
                Ink(); // It covers what was there before.
                Begin("Map: cut faces", Cut.Faces);
                _commands.SetConstantBuffer(_sectionConstants, 0);
                _commands.UpdateConstantBuffer(_sectionConstants, in numbers);
                made.Batch.DrawFaces(_commands, onlyInside);
                _commands.End();
            }
            else if (isFinished)
            {
                return;
            }

            var isHidden = !isFacing && hasDepth;
            Lines("Map: around cut faces", isHidden ? _usual.Spatial : _usual.Lines, 1, isHidden && !view.IsFlat ? Pull : 0, [made.Batch.Lines(onlyInside)], push: isHidden && view.IsFlat ? -2 * view.Camera.Zoom : 0);
        }

        // True when the depth buffer knows afterwards what is in front.
        bool Run(IReadOnlyList<LookStep> wanted, Part part)
        {
            var (hasGround, isSolid) = (false, false);
            for (var i = 0; i < wanted.Count; i++)
            {
                var step = wanted[i];
                if (step.Pass is not (null or LinePass { Shader: null }) && ViewFrame.IsInPicture(step.Pass))
                {
                    Ink();
                }

                switch (step)
                {
                    case { Cleared: { } empty }:
                        Clear(empty);
                        break;
                    case { Pass: null }:
                        Ground();
                        break;
                    case { Pass: LinePass { Shader: null } pass }:
                        var set = pass.Test switch { LookDepth.Any => editor.Lines, LookDepth.Behind => editor.Hidden, _ => editor.Spatial };
                        var pull = pass.Test == LookDepth.Any || view.IsFlat ? 0 : Pull;
                        Lines("Map: edges", set, pass.Opacity, pull, part.Blocks.Select(blocks => blocks.Lines), part.Things, push: view.IsFlat && pass.Test != LookDepth.Any ? -2 * view.Camera.Zoom : 0,
                            fading: pass.Fading, width: pass.Width, withSeams: pass.WithSeams);
                        break;
                    case { Pass: LinePass pass }:
                        OwnLines(pass, part);
                        break;
                    case { Pass: FacePass { Which: LookFaces.SeeThrough } } when !_geometry.HasSeeThrough:
                        break;
                    case { Pass: FacePass pass }:
                        OwnFaces(pass, part);
                        isSolid |= pass is { Depth: null, Test: LookDepth.Solid } && (!isSmooth || ViewFrame.IsInPicture(pass));
                        break;
                    case { Pass: ScreenPass pass }:
                        Screen(pass);
                        break;
                }

                // Of a smooth target its average is enough for whoever reads it, as soon as nobody draws into it any more.
                foreach (var into in (step.Pass?.Into ?? []).Cast<LookTarget>().Where(into => into.IsSmooth && !wanted.Skip(i + 1).Any(later => later.Pass?.Into.Contains(into) == true)))
                {
                    _commands.Forget(target.Of(_factory, into).Color!);
                }
            }

            if (!hasGround && !isFinished && ReferenceEquals(wanted, steps))
            {
                Ground();
            }

            return isSolid;

            void Ground()
            {
                hasGround = true;
                if (!view.IsFlat && ReferenceEquals(wanted, steps))
                {
                    DrawGround();
                }
            }
        }

        // -----------------------------------------------------------------------------------------------------
        // Passes of looks
        // -----------------------------------------------------------------------------------------------------

        void Clear(LookTarget which)
        {
            cleared.Add(which);
            var (color, depth) = target.Of(_factory, which);
            _commands.Begin($"Look: clear {which.Name}", null);
            if (which.Format == null)
            {
                _commands.SetRenderTarget(color, depth);
                _commands.ClearRenderTarget(color, background);
                _commands.ClearDepthStencil(depth, 1, 0);
            }
            else if (which.IsDepth)
            {
                _commands.ClearDepthStencil(depth, 1, 0);
            }
            else
            {
                _commands.ClearRenderTarget(color, new Color4(0, 0, 0, 0));
            }

            _commands.End();
        }

        TextureView Use(LookTarget which)
        {
            if (which.Format != null && !cleared.Contains(which))
            {
                Clear(which);
            }

            return which.IsDepth ? target.Of(_factory, which).Depth! : target.Of(_factory, which).Color!;
        }

        // Selects the targets, the numbers and the inputs of a pass. What it gives back does the same for the next pipeline.
        Action<IPipeline> Prepare(LookPass pass, LookTarget? depth, bool isMoving = false)
        {
            var (colors, behind) = TargetsOf(pass, depth);
            var inputs = pass.Inputs.Select(input => Use((LookTarget)input)).ToArray();
            var numbers = FrameOf(pass, colors[0].Width, colors[0].Height, isMoving);
            return pipeline =>
            {
                _commands.Begin($"Look: {pass.Name}", pipeline);
                _commands.SetRenderTargets(colors, behind!);
                _commands.SetViewport(new Viewport(0, 0, colors[0].Width, colors[0].Height));
                _commands.SetConstantBuffer(_frameConstants, 1);
                _commands.UpdateConstantBuffer(_frameConstants, in numbers);
                if (pass.WithLight)
                {
                    light!.Value.Bind(_commands, _clamped);
                }

                for (var i = 0; i < inputs.Length; i++)
                {
                    _commands.SetSampler(_clamped, LookShaders.FirstInput + i);
                    _commands.SetTexture(inputs[i], LookShaders.FirstInput + i);
                }
            };
        }

        (TextureView[] Colors, TextureView? Depth) TargetsOf(LookPass pass, LookTarget? depth)
        {
            var into = pass.Into.Count == 0 ? [LookTarget.Picture] : pass.Into.Cast<LookTarget>().ToArray();
            // The depth of a smooth picture has several samples too, so it does not go with what is not smooth.
            var other = depth is { IsDepth: false } && isSmooth && !ViewFrame.IsInPicture(pass) ? pass is LinePass { Test: LookDepth.Any } ? null : LookTarget.PlainDepth : depth;
            return (into.Select(Use).ToArray(), other == null ? null : other.IsDepth ? Use(other) : picture.DepthStencilView);
        }

        void Screen(ScreenPass pass)
        {
            // The same depth buffer as before, where that is possible, lets a graphics card go on without writing the picture to memory.
            Prepare(pass, pass.Into.Count == 0 || pass.Into[0].Name.Length == 0 ? LookTarget.Picture : null)(_lookPipelines.Of(pass, isFinished).Hand);
            _commands.Draw(3);
            _commands.End();
        }

        void OwnFaces(FacePass pass, Part part)
        {
            var set = pipelines.Of(pass, isFinished);
            var begin = Prepare(pass, (LookTarget?)pass.Depth ?? LookTarget.Picture);
            var of = ConstantsOf(default);
            MaterialScript? script = null;
            var hand = new HandConstants { Matrices = new ModelViewProjection(Matrix.Identity, constants.View, constants.Projection), Cut = plane };
            if (!pass.WithImages)
            {
                Hand(null, batch => batch.DrawAll(_commands), part.Blocks.SelectMany(blocks => (SkinBatch[])[blocks.Plain, blocks.Skins]));
                part.Things.DrawAllFaces(_commands, () => Things(set.Boxes, of), () => Things(set.Others, of));
                if (part.Surfaces?.Materials.Count > 0)
                {
                    Ground(part.Surfaces, null, null, default);
                }

                return;
            }

            var none = _textures.Of("");
            Hand(none, batch => batch.DrawAll(_commands), part.Blocks.Select(blocks => blocks.Plain));
            part.Things.DrawFaces(_commands, () => Things(set.Boxes, of, none), () => Things(set.Others, of, none));
            var usual = (Set: set, Begin: begin);
            Action<IPipeline>? moving = null;
            (TextureView[] Colors, TextureView? Depth)? into = null;
            foreach (var material in _geometry.SkinMaterials)
            {
                if (!_geometry.OtherMaterials.Contains(material))
                {
                    continue; // Only grounds have it.
                }

                var texture = _textures.Of(material);
                (set, begin, script) = (usual.Set, usual.Begin, null);
                if (texture.Script is { } drawn)
                {
                    // It is in only one of both passes: what can be looked through somewhere is drawn after everything else.
                    if (pass.Which != LookFaces.All && pass.Which == LookFaces.SeeThrough != drawn.Wanted.Average.Transparency > 0)
                    {
                        continue;
                    }

                    texture = Choose(drawn, texture, false);
                }

                var hands = part.Blocks.Select(blocks => blocks.Skins).Where(batch => batch.Has(material)).ToList();
                hand.Tint = texture.Tint with { W = 1 };
                Hand(texture, batch => batch.Draw(_commands, material), hands);
                var isSeen = hands.Count > 0;
                if (_geometry.ImageFor(material) is (> 0 and var number, { } image))
                {
                    var own = ConstantsOf(texture.Tint);
                    own.First = new Vector4(0, number, image.Width, image.Height);
                    part.Things.DrawFaces(_commands, () => Things(set.Boxes, own, texture), () => Things(set.Others, own, texture), number);
                    isSeen |= part.Things.Sees(number);
                }

                target.IsMoving |= isSeen && script?.Shader.UsesTime == true;
            }

            foreach (var material in part.Surfaces?.Materials ?? [])
            {
                var texture = _geometry.SkinMaterials.Contains(material) ? _textures.Of(material) : none;
                (set, begin, script) = (usual.Set, usual.Begin, null);
                if (texture.Script is { } drawn)
                {
                    if (pass.Which != LookFaces.All && pass.Which == LookFaces.SeeThrough != drawn.Wanted.Average.Transparency > 0)
                    {
                        continue;
                    }

                    texture = Choose(drawn, texture, true);
                }

                var image = _geometry.ImageFor(material).Image;
                var isSeen = Ground(part.Surfaces!, material, texture, image == null ? default : new Vector4(ReferenceEquals(image, MaterialTextures.Calculated) ? 0 : image.Width, image.Height, 0, 0),
                    image == null ? default : texture.Tint with { W = 1 });
                target.IsMoving |= isSeen && script?.Shader.UsesTime == true;
            }

            return;

            bool Ground(SurfaceBatch surfaces, string? material, MaterialTexture? image, Vector4 size, Vector4 tint = default)
            {
                begin(script == null ? pipelines.Of(pass, isFinished, true).Hand : set.Hand);
                _commands.SetConstantBuffer(_surfaceConstants, 0);
                _commands.SetStructuredBuffer(_geometry.Looks, 3);
                Bind(image);
                var isAny = surfaces.Draw(_commands, cut, material, _surfaceConstants, new SurfaceConstants { View = constants.View, Projection = constants.Projection, Image = size, Tint = tint, Cut = plane },
                    _geometry.Shapes.NumberOf);
                _commands.End();
                return isAny;
            }

            // The newest version that is ready. When none ever was, the colour that it has on the whole.
            MaterialTexture Choose(DrawnScript drawn, MaterialTexture texture, bool isSurface)
            {
                var (colors, behind) = into ??= TargetsOf(pass, (LookTarget?)pass.Depth ?? LookTarget.Picture);
                foreach (var version in drawn.Versions)
                {
                    if (pipelines.Of(pass, isFinished, version.Shader, colors, behind, isSurface) is not { } ready)
                    {
                        continue;
                    }

                    if (!ReferenceEquals(drawn.Last, version))
                    {
                        drawn.Last = version;
                        pipelines.Notice(); // The one before is not needed any more.
                    }

                    (set, script) = (ready, version);
                    begin = version.Shader.UsesTime ? moving ??= Prepare(pass, (LookTarget?)pass.Depth ?? LookTarget.Picture, true) : usual.Begin;
                    return texture;
                }

                var color = drawn.Wanted.Average.Color is { } average ? new Vector4(average.R, average.G, average.B, 255) / 255f : Vector4.One;
                return texture with { Tint = texture.Tint * color };
            }

            void Hand(MaterialTexture? image, Action<SkinBatch> draw, IEnumerable<SkinBatch> batches)
            {
                begin(set.Hand);
                _commands.SetConstantBuffer(_handConstants, 0);
                _commands.UpdateConstantBuffer(_handConstants, in hand);
                _commands.SetStructuredBuffer(_geometry.Looks, 3);
                Bind(image);
                foreach (var batch in batches)
                {
                    draw(batch);
                }

                _commands.End();
            }

            Action<int> Things(IPipeline pipeline, ThingConstants numbers, MaterialTexture? image = null)
            {
                begin(pipeline);
                _commands.SetConstantBuffer(_thingConstants, 0);
                _commands.SetStructuredBuffer(_geometry.Looks, 3);
                Bind(image);
                return StartAt(numbers);
            }

            void Bind(MaterialTexture? image)
            {
                if (script != null)
                {
                    if (script.Settings.Length > 0 || script.Shader.Shared.Length > 0)
                    {
                        var settings = new ScriptConstants();
                        script.Settings.CopyTo(settings);
                        for (var i = 0; i < script.Shader.Shared.Length; i++)
                        {
                            // What is no ground knows only the values that the level has one of.
                            var value = script.Shader.Shared[i];
                            var own = value.IsPerCell ? null : _scene?.Document?.Values.ValueOf(value.Name);
                            settings[Layer.Scripts.ScriptShader.MostSettings + i / 4][i % 4] = own == null ? value.Default : (float)LevelValues.NumberOf(own);
                        }

                        _commands.SetConstantBuffer(_scriptConstants, LookShaders.Settings);
                        _commands.UpdateConstantBuffer(_scriptConstants, in settings);
                    }

                    for (var i = 0; i < script.Shader.Images.Length; i++)
                    {
                        _commands.SetSampler(_repeating, LookShaders.ScriptImages[i]);
                        _commands.SetTexture(_textures.PictureOf(script.Shader.Images[i]), LookShaders.ScriptImages[i]);
                    }
                }
                else if (image is { } shown)
                {
                    _commands.SetSampler(_repeating, LookShaders.Image);
                    _commands.SetTexture(shown.Image, LookShaders.Image);
                    _commands.SetSampler(_repeating, LookShaders.Bumps);
                    _commands.SetTexture(shown.Bumps, LookShaders.Bumps);
                }
            }
        }

        void OwnLines(LinePass pass, Part part)
        {
            var set = pipelines.Of(pass, isFinished);
            var begin = Prepare(pass, LookTarget.Picture);
            var own = constants;
            own.Screen.Z *= pass.Width;
            var isPulled = pass.Test is LookDepth.InFront or LookDepth.Solid;
            // What is only nearly in front may be on a face that somebody looks along, or right behind an edge, where a depth buffer would cut it off in steps. So it gets a lot of room. A tree has too many lines for that,
            // and no large faces.
            var isNear = pass.Test == LookDepth.Near;
            own.Style = new Vector4(pass.Opacity, view.IsFlat ? 0 : isNear ? 0.5f : isPulled ? Pull : 0, isNear ? 0.35f : 0, !view.IsFlat ? 0 : isNear ? -24 * view.Camera.Zoom : isPulled ? -2 * view.Camera.Zoom : 0);
            own.Short = ShortFor(pass.Fading, pass.Width);
            own.Seam = new Vector4(pass.WithSeams ? 1 : 0, 1, scale, pass.Test is LookDepth.Any or LookDepth.Near ? 0 : 1); // Its shader says how they look.
            begin(set.Hand);
            _commands.SetConstantBuffer(_lineConstants, 0);
            _commands.UpdateConstantBuffer(_lineConstants, in own);
            foreach (var blocks in part.Blocks)
            {
                blocks.Lines.DrawLines(_commands);
            }

            _commands.End();
            var of = ConstantsOf(default) with { Screen = own.Screen, Style = own.Style, Short = own.Short, Seam = own.Seam };
            part.Things.DrawLines(_commands, () => Things(set.Boxes), () => Things(set.Others));

            Action<int> Things(IPipeline pipeline)
            {
                begin(pipeline);
                _commands.SetConstantBuffer(_thingConstants, 0);
                return StartAt(of);
            }
        }

        // The numbers of short lines count in parts of the usual width.
        Vector4 ShortFor(LineFading? fading, float width)
        {
            if (fading is not { } wanted)
            {
                return Vector4.Zero;
            }

            var away = 1f;
            if (view.IsFlat)
            {
                // In a flat view everything is equally far away: as far as a 3D view with 450 points in its height is when it shows as much.
                // A drawing keeps small things a little longer.
                away = Math.Clamp((view.Camera.Zoom * 390 - FarAway.X) / (FarAway.Y - FarAway.X), 0, 1);
            }

            return new Vector4(view.IsFlat ? 1e-7f : FarAway.X, view.IsFlat ? 1e-6f : FarAway.Y, wanted.Gone * away / width, wanted.Whole * away / width);
        }

        FrameConstants FrameOf(LookPass pass, float width, float height, bool isMoving)
        {
            var eye = view.IsFlat ? view.Camera.Target + view.Forward * nearest : view.Camera.Position;
            var result = new FrameConstants
            {
                Right = new Vector4(view.Right, 1 / projection.M11), Up = new Vector4(view.Up, 1 / projection.M22), Forward = new Vector4(view.Forward, view.IsFlat ? 1 : 0),
                Eye = new Vector4(eye, frame.IsMoving || isMoving ? time : 0), Size = new Vector4(viewport.Width, viewport.Height, scale, 0),
                Target = new Vector4(width, height, view.IsFlat ? 0 : nearest, view.IsFlat ? farthest - nearest : farthest), Light = Palette.Light, Shade = Palette.Shades,
                Pane = Color(Palette.Pane), Wire = Color(Palette.Wire), Surface = Color(Palette.Surface), Text = Color(Palette.Text), Accent = Color(Palette.Accent)
            };
            var values = MemoryMarshal.CreateSpan(ref result.First, LookShaders.MostValues);
            for (var i = 0; i < pass.Values.Count; i++)
            {
                values[i] = pass.Values[i];
            }

            return result;

            static Vector4 Color(uint color)
            {
                return new Vector4(Palette.Rgb(color), 1);
            }
        }

        // -----------------------------------------------------------------------------------------------------
        // Passes of the editor
        // -----------------------------------------------------------------------------------------------------

        void Lines(string name, PipelineSet pipelines, float opacity, float pull, IEnumerable<LineBatch> batches, ThingBatch? things = null, float push = 0, LineFading? fading = null, float width = 1, bool withSeams = false)
        {
            var drawn = batches.Where(batch => batch.LineCorners > 0).ToList();
            if (drawn.Count == 0 && things is not { SeesLines: true })
            {
                return;
            }

            waiting.Add(() =>
            {
                constants.Style = new Vector4(opacity, pull, 0, push);
                constants.Short = ShortFor(fading, width);
                constants.Seam = new Vector4(withSeams ? 0.45f : 0, 0.7f, scale, ReferenceEquals(pipelines, editor.Lines) || ReferenceEquals(pipelines, _usual.Lines) ? 0 : 1);
                constants.Screen.Z = scale * 1.15f * width;
                Begin(name, pipelines.Hand, true);
                _commands.SetConstantBuffer(_lineConstants, 0);
                _commands.UpdateConstantBuffer(_lineConstants, in constants);
                foreach (var batch in drawn)
                {
                    batch.DrawLines(_commands);
                }

                _commands.End();
                var of = ConstantsOf(default);
                things?.DrawLines(_commands, () => BeginThings(name, pipelines.Boxes, of, inInk: true), () => BeginThings(name, pipelines.Others, of, inInk: true));
            });
        }

        // Draws the lines that wait into a picture of their own, where the strongest wins.
        TextureView DrawInk()
        {
            var ink = target.Of(_factory, LookTarget.Ink with { IsSmooth = isSmooth }).Color!;
            _commands.Begin("Map: empty ink", null);
            _commands.SetRenderTarget(ink, picture.DepthStencilView);
            _commands.ClearRenderTarget(ink, new Color4(0, 0, 0, 0));
            _commands.End();
            foreach (var line in waiting)
            {
                line();
            }

            waiting.Clear();
            return ink;
        }

        // Lays the lines that wait over what is there, because something else comes on top of them.
        void Ink()
        {
            if (waiting.Count > 0)
            {
                var ink = DrawInk();
                if (isSmooth)
                {
                    _commands.Forget(ink); // Only its samples. What is read is the average.
                }

                Lay(ink, null, _laid);
            }
        }

        // The last step. A smooth picture is averaged here, together with the lines over it, so it is read only once.
        void Finish()
        {
            if (!isSmooth)
            {
                Ink();
                _commands.Forget(picture.DepthStencilView);
                return;
            }

            _commands.Forget(picture.TextureView);
            var ink = waiting.Count > 0 ? DrawInk() : null;
            if (ink != null)
            {
                _commands.Forget(ink);
            }

            _commands.Forget(picture.DepthStencilView);
            Lay(picture.TextureView, ink, ink == null ? _copied : _joined, true);
        }

        void Lay(TextureView from, TextureView? over, IPipeline pipeline, bool isLast = false)
        {
            _commands.Begin(isLast ? "Map: finished" : "Map: ink", pipeline);
            _commands.SetRenderTarget(isLast ? target.Picture.TextureView : picture.TextureView, isLast ? null : picture.DepthStencilView);
            _commands.SetViewport(viewport);
            _commands.SetSampler(null, 0);
            _commands.SetTexture(from, 0);
            if (over != null)
            {
                _commands.SetSampler(null, 1);
                _commands.SetTexture(over, 1);
            }

            _commands.Draw(3);
            _commands.End();
        }

        // Around the camera. The lines are twice as far apart whenever it is twice as high, and one goes over into the other. They fade with the distance, so
        // the end is never seen.
        void DrawGround()
        {
            var height = Math.Max(Math.Abs(view.Camera.Position.Y), Vector3.Distance(view.Camera.Position, view.Camera.Target) * 0.35f);
            var least = Math.Max(gridSize, 1 / 32f);
            var level = Math.Max(MathF.Log2(height / 14 / least) + 1, 0);
            var step = least * MathF.Pow(2, MathF.Floor(level));
            var between = level - MathF.Floor(level);
            var end = least * MathF.Pow(2, level) * 60;
            var whole = step * 16;
            var numbers = new GroundConstants
            {
                View = constants.View, Projection = constants.Projection,
                Place = new Vector4(MathF.Round(view.Camera.Position.X / whole) * whole, MathF.Round(view.Camera.Position.Z / whole) * whole, end + whole, scale * 1.15f),
                Steps = new Vector4(step, between, end, 0.6f), Minor = ColorOf(Palette.GroundMinor), Major = ColorOf(Palette.GroundMajor), AxisX = ColorOf(Palette.AxisX), AxisZ = ColorOf(Palette.AxisZ)
            };
            Begin("Map: ground", _groundLines);
            _commands.SetConstantBuffer(_groundConstants, 0);
            _commands.UpdateConstantBuffer(_groundConstants, in numbers);
            _commands.Draw(6);
            _commands.End();
        }

        static Vector4 ColorOf(uint color)
        {
            return new Vector4(Palette.Rgb(color), 1);
        }

        // Something in front is drawn a little nearer to the viewer, at the same place in the picture. Otherwise it would be mixed in stripes with a face
        // of the level that it lies in and that has other corners.
        void Faces(string name, PipelineSet pipelines, IEnumerable<LineBatch> batches, ThingBatch? things = null, bool isInFront = false)
        {
            var seen = !isInFront ? constants.View : constants.View * (view.IsFlat ? Matrix.Translation(0, 0, 2 * view.Camera.Zoom) : Matrix.Scaling(1 - Pull));
            var matrices = new FaceConstants { Matrices = new ModelViewProjection(Matrix.Identity, seen, constants.Projection), Cut = plane };
            Begin(name, pipelines.Hand);
            _commands.SetConstantBuffer(_faceConstants, 0);
            _commands.UpdateConstantBuffer(_faceConstants, in matrices);
            foreach (var batch in batches)
            {
                batch.DrawTriangles(_commands);
            }

            _commands.End();
            var of = ConstantsOf(default) with { View = seen };
            things?.DrawFaces(_commands, () => BeginThings(name, pipelines.Boxes, of, true), () => BeginThings(name, pipelines.Others, of, true));
        }

        ThingConstants ConstantsOf(Vector4 tint)
        {
            return new ThingConstants
            {
                View = constants.View, Projection = constants.Projection, Screen = constants.Screen, Style = constants.Style, Short = constants.Short, Seam = constants.Seam,
                Eye = view.IsFlat ? new Vector4(-view.Forward, 0) : new Vector4(view.Camera.Position, 1), Light = Palette.Light, Shades = Palette.Shades, Tint = tint, Cut = plane
            };
        }

        Action<int> BeginThings(string name, IPipeline pipeline, ThingConstants of, bool haveFaces = false, bool inInk = false)
        {
            Begin(name, pipeline, inInk);
            _commands.SetConstantBuffer(_thingConstants, 0);
            if (haveFaces)
            {
                _commands.SetStructuredBuffer(_geometry.Looks, 3);
            }

            return StartAt(of);
        }

        Action<int> StartAt(ThingConstants of)
        {
            return first =>
            {
                of.First.X = first;
                _commands.UpdateConstantBuffer(_thingConstants, in of);
            };
        }

        void Begin(string name, IPipeline pipeline, bool inInk = false)
        {
            _commands.Begin(name, pipeline);
            _commands.SetRenderTarget(inInk ? target.Of(_factory, LookTarget.Ink with { IsSmooth = isSmooth }).Color! : picture.TextureView, picture.DepthStencilView);
            _commands.SetViewport(viewport);
        }
    }

    // The camera of a flat view is between two planes that are infinitely far apart, as far as a depth buffer with its few digits is concerned.
    // So here it stands right before the level. What is seen is the same.
    private (Matrix View, Matrix Projection, float Nearest, float Farthest) Matrices(MapView view)
    {
        var eye = view.IsFlat ? view.Camera.Target : view.Camera.Position;
        var (nearest, farthest) = (float.PositiveInfinity, float.NegativeInfinity);
        foreach (var corner in _geometry.Bounds is { } bounds ? bounds.Corners() : [view.Camera.Target])
        {
            var depth = Vector3.Dot(corner - eye, view.Forward);
            (nearest, farthest) = (Math.Min(nearest, depth), Math.Max(farthest, depth));
        }

        if (!view.IsFlat)
        {
            nearest = Math.Max(nearest, 0.05f);
            return (view.ViewMatrix(), view.ProjectionMatrix(), nearest, Math.Max(farthest, nearest + 0.1f));
        }

        // Room for what is drawn a little before or behind the level.
        var margin = 1 + _outlineDepth + (farthest - nearest) * 0.01f;
        (nearest, farthest) = (nearest - margin, farthest + margin);
        var half = view.Size * (view.Camera.Zoom * 0.5f);
        eye += view.Forward * nearest;
        return (Matrix.LookAtRH(eye, eye + view.Forward, view.Up), Matrix.OrthoOffCenterRH(-half.X, half.X, -half.Y, half.Y, 0, farthest - nearest), nearest, farthest);
    }

    // A sheet in the colour of the background, as large as the view and close to the end of what can be seen.
    private void DrawVeil(LineBatch veil, MapView view, float opacity)
    {
        var (width, height) = (view.Size.X, view.Size.Y);
        Vector3[] corners = [Far(-1, -1), Far(width + 1, -1), Far(width + 1, height + 1), Far(-1, height + 1)];
        var color = new Vector4(Palette.Rgb(Palette.Pane), opacity);
        veil.Clear();
        veil.Triangle(corners[0], corners[1], corners[2], color);
        veil.Triangle(corners[0], corners[2], corners[3], color);
        veil.Upload();

        Vector3 Far(float x, float y)
        {
            var ray = view.RayAt(new Vector2(x, y));
            return ray.At(MapView.Reach(view.Camera) * 0.9f / Vector3.Dot(ray.Direction, view.Forward));
        }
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

    // For what is smooth. More look hardly better, and four are what every graphics card can do.
    private const int Samples = 4;

    // So many pieces are a crowd, see IViewFrame.IsCrowded.
    private const int Crowd = 20_000;

    private static SwapChainDescriptor Describe(int width, int height, int samples = 1)
    {
        return new SwapChainDescriptor(width, height, true, false, SwapEffect.Discard, depthStencilFormat: Format.D32Float, samples: samples);
    }

    /// <summary>What a look draws: the level, or what the person is inside of.</summary>
    private readonly record struct Part(IReadOnlyList<BlockBatch> Blocks, ThingBatch Things, SurfaceBatch? Surfaces = null);

    private sealed record LookNumber(int Value);

    /// <summary>What the editor itself draws with: lines that nothing hides, those that are in front, those that are behind something, faces in a colour, faces that hide everything, and faces over everything.</summary>
    private sealed record EditorPipelines(PipelineSet Lines, PipelineSet Spatial, PipelineSet Hidden, PipelineSet Tint, PipelineSet Veiled, IPipeline Over);

    /// <summary>All of it once more for views that are cut open, and what draws the cut faces, also into the pictures of shadows.</summary>
    private sealed record CutPipelines(LookPipelines Looks, EditorPipelines Editor, IPipeline Faces, IPipeline Shadows);

    /// <summary>All that belongs to one view, whatever it is called and however many there are. Its ground and veil too: several 3D views are drawn in the same frame, each with its own.</summary>
    private sealed class Target(IGraphicsFactory factory, SwapChainDescriptor size) : IDisposable
    {
        public ISwapChain Picture
        {
            get;
        } = factory.CreateSwapchain(size);

        private ISwapChain? _drawn;

        /// <summary>What everything is drawn into: the picture itself, or one with several samples for every pixel, of which the picture is made at the end.</summary>
        public ISwapChain Drawn => _drawn ?? Picture;

        /// <summary>Has that one made when it is needed, and given back when it is not. It takes a lot of memory.</summary>
        public void IsSmooth(IGraphicsFactory from, bool isWanted)
        {
            if (!isWanted)
            {
                DropDrawn();
            }
            else
            {
                _drawn ??= from.CreateSwapchain(Describe(Size.Item1, Size.Item2, Samples));
            }
        }

        public void DropDrawn()
        {
            _drawn?.Dispose();
            _drawn = null;
        }

        public LineBatch Veil
        {
            get;
        } = new(factory);

        /// <summary>The number of the last frame in which somebody wanted to see it.</summary>
        public int DrawnAt
        {
            get;
            set;
        }

        public (int, int) Size
        {
            get;
            set;
        }

        /// <summary>What was drawn last time. When it is the same again there is nothing to do.</summary>
        public (LevelCamera, Vector2, int, int, int, int, int, float, int, ViewSection?, bool) Shows
        {
            get;
            set;
        }

        public void Dispose()
        {
            Picture.Dispose();
            DropDrawn();
            Veil.Dispose();
            NearShadows.Dispose();
            DropSection();
            DropLooks();
        }

        /// <summary>The cut faces, and the shadows without what is cut away. Only there while the view is cut.</summary>
        public (SectionBatch Batch, LightPictures Light)? Section
        {
            get;
            set;
        }

        public void DropSection()
        {
            Section?.Batch.Dispose();
            Section?.Light.Dispose();
            Section = null;
        }

        /// <summary>Whether its look shows something else a moment later.</summary>
        public bool IsMoving
        {
            get;
            set;
        }

        /// <summary>Whether something in it hides the grid of a flat view.</summary>
        public bool IsCovering
        {
            get;
            set;
        }

        /// <summary>The shadows around its camera, when it has a camera in a large level.</summary>
        public ShadowPicture NearShadows
        {
            get;
        } = new();

        private readonly Dictionary<LookTarget, (ITexture? Texture, ISwapChain? Depth)> _looks = [];

        public (TextureView? Color, TextureView? Depth) Of(IGraphicsFactory factory, LookTarget which)
        {
            if (which.Format == null)
            {
                return (Drawn.TextureView, Drawn.DepthStencilView);
            }

            if (!_looks.TryGetValue(which, out var made))
            {
                var (width, height) = (Math.Max((int)MathF.Ceiling(Size.Item1 * which.Part), 1), Math.Max((int)MathF.Ceiling(Size.Item2 * which.Part), 1));
                if (which.IsDepth)
                {
                    made.Depth = factory.CreateSwapchain(Describe(width, height));
                }
                else
                {
                    using var textures = factory.CreateTextureFactory();
                    made.Texture = textures.CreateRenderTarget(width, height, which.Format.Value, which.IsSmooth ? Samples : 1);
                }

                _looks.Add(which, made);
            }

            return (made.Texture?.View, made.Depth?.DepthStencilView);
        }

        /// <summary>Gives back what the look before this one has needed. On a large screen that is a lot of memory.</summary>
        public void DropUnused(IReadOnlyList<LookStep> steps)
        {
            if (_looks.Count == 0)
            {
                return;
            }

            var used = steps.SelectMany(step => step.Cleared != null ? [step.Cleared]
                : step.Pass == null ? [] : step.Pass.Into.Concat(step.Pass.Inputs).Append((step.Pass as FacePass)?.Depth).OfType<LookTarget>()).ToHashSet();
            foreach (var gone in _looks.Keys.Where(which => !used.Contains(which) && !IsOwn(which)).ToList())
            {
                Drop(gone);
            }
        }

        // What the editor itself needs beside the picture. The ink has as many samples as the picture.
        private bool IsOwn(LookTarget which)
        {
            return which == LookTarget.PlainDepth || which == LookTarget.Ink with { IsSmooth = _drawn != null };
        }

        public void DropLooks()
        {
            foreach (var which in _looks.Keys.ToList())
            {
                Drop(which);
            }
        }

        private void Drop(LookTarget which)
        {
            _looks.Remove(which, out var made);
            made.Texture?.Dispose();
            made.Depth?.Dispose();
        }
    }
}
