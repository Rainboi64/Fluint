//
// LevelGeometry.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The lines and faces of all objects on the graphics card.</summary>
/// <remarks>
///     One buffer per object would mean thousands of draw calls; one buffer for everything would mean copying the whole
///     level whenever a single crate moves. So the objects are packed into chunks, and only a chunk with a changed object
///     in it is copied again. The colours are in there too, so a changed theme or material copies all of them. Images are not:
///     they come and go without that.
///     <para>
///         Some things look different in a finished picture: a block that means something to the game has its own material there instead of
///         the colour of the editor, and the marks of lights and other points are not there at all. So a chunk has three parts: what is the
///         same in both, what is only there while somebody works, and what is only in a finished picture.
///     </para>
///     <para>
///         Copies are not in chunks. There can be very many of them, and many look the same, so they are in
///         <see cref="Things" />.
///     </para>
/// </remarks>
internal sealed class LevelGeometry(IGraphicsFactory factory, IMaterialPalette materials, MaterialTextures textures, IMaterials? library = null) : IDisposable
{
    public const int ChunkSize = 64;

    private readonly List<Chunk> _chunks = [];
    private readonly Dictionary<string, Vector3> _materialColors = [];
    private readonly Dictionary<string, (byte R, byte G, byte B)?> _imageColors = [];
    private long _imagesVersion;
    private readonly Dictionary<string, MaterialImage?> _materialImages = [];
    private readonly List<bool> _hasImage = [];
    private readonly HashSet<SceneObject> _present = [];
    private readonly HashSet<int> _shownMaterials = [];
    private readonly ShapeStore _shapes = new(factory);
    private readonly Dictionary<SceneObject, (int Place, int Version)> _placed = [];
    private IStructuredBuffer? _looks;
    private readonly Dictionary<SceneObject, int> _slots = [];
    private int _materialVersion = -1;
    private int _paletteVersion = -1;
    private ThingBatch? _things;
    private readonly GroundBatch _grounds = new(factory);
    private int _version = -1;
    private readonly Dictionary<string, SolidLook> _solidLooks = [];
    private SolidTree? _solids;
    private (int Scene, int Colors) _solidsOf = (-1, -1);
    private bool _areSolidsRecolored;
    private int _recolored;

    /// <summary>How many chunks were copied in total. For measuring and tests.</summary>
    public int Uploads
    {
        get;
        private set;
    }

    /// <summary>The blocks by hand that a view may see something of.</summary>
    /// <param name="cut">The view.</param>
    /// <param name="isFinished">Whether for a finished picture. Shadows are always those of one.</param>
    public IEnumerable<BlockBatch> BlocksIn(ViewCut cut, bool isFinished)
    {
        return _chunks.Where(chunk => chunk.Bounds is { } box && cut.Sees(box.Min, box.Max))
            .SelectMany(chunk => (BlockBatch[])[chunk.Always, isFinished ? chunk.Finished : chunk.Working]).Concat(_grounds.LinesIn(cut));
    }

    /// <summary>All ground.</summary>
    public GroundBatch Grounds => _grounds;

    /// <summary>The copies.</summary>
    public ThingBatch Things => _things ??= new ThingBatch(_shapes, factory);

    /// <summary>The shapes of those, and of whatever else is drawn from them.</summary>
    public ShapeStore Shapes => _shapes;

    /// <summary>By number in <see cref="ShapeStore.Materials" />: whether it is drawn with an image.</summary>
    public IReadOnlyList<bool> HasImage => _hasImage;

    /// <summary>The colours of these materials on the graphics card, and how they reflect light.</summary>
    public IStructuredBuffer? Looks => _looks;

    /// <summary>The number of a material in <see cref="ShapeStore.Materials" />, and its image. No number when no copy has it.</summary>
    public (int Number, MaterialImage? Image) ImageFor(string material)
    {
        return (Math.Max(_shapes.Materials.IndexOf(material), 0), ImageOf(material));
    }

    /// <summary>Around everything that is drawn, or null when that is nothing.</summary>
    public LevelBounds? Bounds
    {
        get;
        private set;
    }

    /// <summary>The same for what is solid and could throw a shadow: without the marks of lights and other points, and without areas that only the game knows about.</summary>
    public LevelBounds? SolidBounds
    {
        get;
        private set;
    }

    /// <summary>How many pieces are drawn: every block, and all that a copy is made of.</summary>
    public int Pieces
    {
        get;
        private set;
    }

    /// <summary>Whether some material can be looked through.</summary>
    public bool HasSeeThrough
    {
        get;
        private set;
    }

    /// <summary>The materials of those faces.</summary>
    public IReadOnlySet<string> SkinMaterials
    {
        get;
        private set;
    } = new SortedSet<string>(StringComparer.Ordinal);

    /// <summary>Those among them that something has which is no ground.</summary>
    public IReadOnlySet<string> OtherMaterials
    {
        get;
        private set;
    } = new HashSet<string>();

    /// <summary>All solids as they are now, or null when nobody has asked for them.</summary>
    public SolidTree? Solids => _solids;

    /// <summary>All solids for following rays through the level, brought up to date. Only who asks for them pays for them.</summary>
    /// <param name="budget">What is large and new is made in parts that take about so long. <see cref="TimeSpan.MaxValue" /> makes all of it.</param>
    /// <returns>Where something is different from the last time, and whether it is all there. Until then they are as they were before.</returns>
    public (SolidTree Tree, IReadOnlyList<TreeBox> Changed, bool IsReady) SolidsOf(MapScene scene, Palette palette, TimeSpan budget)
    {
        _solids ??= new SolidTree(factory);
        if (_solidsOf == (_version, _recolored))
        {
            return (_solids, [], true);
        }

        // Images come one after the other, and mostly the colours stay what they were.
        _areSolidsRecolored |= _solidsOf.Colors != _recolored && _solidLooks.Any(known => LookOf(known.Key) != known.Value);
        if (_areSolidsRecolored)
        {
            _solidLooks.Clear();
        }

        if (budget != TimeSpan.MaxValue && !_solids.Prepare(scene.Shown, Known, _areSolidsRecolored, budget))
        {
            return (_solids, [], false);
        }

        var changed = _solids.Update(scene.Shown, Known, _areSolidsRecolored);
        (_solidsOf, _areSolidsRecolored) = ((_version, _recolored), false);
        return (_solids, changed, true);

        SolidLook Known(string material)
        {
            return _solidLooks.TryGetValue(material, out var look) ? look : _solidLooks[material] = LookOf(material);
        }

        SolidLook LookOf(string material)
        {
            var surface = textures.AverageOf(material) ?? library?.Find(material)?.Surface;
            return new SolidLook(ColorOf(scene, palette, material), surface?.Glow > 0, surface?.Transparency > 0);
        }
    }

    public void Update(MapScene scene, Palette palette)
    {
        var isRecoloured = palette.Version != _paletteVersion || scene.MaterialVersion != _materialVersion || HaveImagesOtherColors();
        if (scene.Version != _version || isRecoloured)
        {
            Fill(scene, palette, isRecoloured);
        }

        textures.Update(scene.Document, SkinMaterials, isRecoloured);
    }

    // Images come one after the other once a level is open. Each time everything is coloured again, but not when an image has only become smaller.
    private bool HaveImagesOtherColors()
    {
        var version = textures.ColorVersion;
        if (version == _imagesVersion)
        {
            return false;
        }

        _imagesVersion = version;
        return _imageColors.Any(known => textures.ColorOf(known.Key) != known.Value);
    }

    private void Fill(MapScene scene, Palette palette, bool isRecoloured)
    {
        if (isRecoloured)
        {
            _imageColors.Clear();
            _materialColors.Clear();
            _materialImages.Clear();
            _recolored++;
        }

        (_version, _paletteVersion, _materialVersion) = (scene.Version, palette.Version, scene.MaterialVersion);
        Assign(scene);
        foreach (var chunk in _chunks)
        {
            if (isRecoloured || chunk.IsChanged())
            {
                chunk.Fill(palette, material => ColorOf(scene, palette, material), ImageOf, _shapes.NumberOf);
                Uploads++;
            }
        }

        (Bounds, SolidBounds, Pieces) = (null, null, 0);
        foreach (var item in scene.Shown.Where(item => item is { HasGeometry: true, IsHidden: false }))
        {
            Bounds = LevelBounds.Union(Bounds, item.DrawnBounds);
            SolidBounds = item.IsMark ? SolidBounds : LevelBounds.Union(SolidBounds, item.DrawnBounds);
            Pieces += item.Shape?.Parts ?? 1;
        }

        Uploads += _grounds.Update(scene, palette) ? 1 : 0;
        Place(scene, palette, isRecoloured);
        foreach (var material in _grounds.Materials)
        {
            _shapes.NumberOf(material);
        }

        _shapes.Upload();
        Things.Upload();
        UpdateLooks(scene, palette, isRecoloured);
        _shownMaterials.Clear();
        Things.AddMaterials(_shownMaterials);
        OtherMaterials = new HashSet<string>(_chunks.SelectMany(chunk => chunk.Always.Skins.Materials.Concat(chunk.Finished.Skins.Materials))
            .Concat(_shownMaterials.Where(number => _hasImage[number]).Select(number => _shapes.Materials[number]!)), StringComparer.Ordinal);
        SkinMaterials = new SortedSet<string>(OtherMaterials.Concat(_grounds.Materials.Where(material => ImageOf(material) != null)), StringComparer.Ordinal);
    }

    /// <summary>A copy with its usual colours, or null for a block.</summary>
    public static Thing? ThingOf(SceneObject item, Palette palette)
    {
        var hasClass = item.Class != null;
        return item.Shape is not { } shape ? null
            : new Thing(shape, item.Pose, hasClass ? palette.Entity : palette.Wire, 1, hasClass ? ThingLook.Shaded : ThingLook.Materials, new Vector4(Palette.Rgb(palette.Entity), 1));
    }

    // Only what is new, gone, moved or looks different.
    private void Place(MapScene scene, Palette palette, bool isRecoloured)
    {
        var changed = 0;
        _present.Clear();
        foreach (var item in scene.Shown)
        {
            if (item is not { HasGeometry: true, IsHidden: false, Shape: not null })
            {
                continue;
            }

            _present.Add(item);
            var isPlaced = _placed.TryGetValue(item, out var known);
            if (isPlaced && known.Version == item.Version && !isRecoloured)
            {
                continue;
            }

            var thing = ThingOf(item, palette)!.Value;
            if (isPlaced)
            {
                Things.Set(known.Place, thing);
            }

            _placed[item] = (isPlaced ? known.Place : Things.Add(thing), item.Version);
            changed++;
        }

        if (_present.Count != _placed.Count)
        {
            foreach (var gone in _placed.Keys.Where(item => !_present.Contains(item)).ToList())
            {
                Things.Remove(_placed[gone].Place);
                _placed.Remove(gone);
                changed++;
            }
        }

        Uploads += changed > 0 ? 1 : 0;
    }

    private void UpdateLooks(MapScene scene, Palette palette, bool isRecoloured)
    {
        if (!isRecoloured && _hasImage.Count == _shapes.Materials.Count)
        {
            return;
        }

        _hasImage.Clear();
        HasSeeThrough = false;
        var looks = new Vector4[_shapes.Materials.Count * 2];
        for (var i = 0; i < _shapes.Materials.Count; i++)
        {
            var material = _shapes.Materials[i];
            _hasImage.Add(material != null && ImageOf(material) != null);
            var surface = (material == null ? null : textures.AverageOf(material) ?? library?.Find(material)?.Surface) ?? new MaterialSurface(null);
            HasSeeThrough |= surface.Transparency > 0;
            looks[i * 2 + 1] = new Vector4(surface.Roughness, surface.Metalness, surface.Glow, surface.Transparency);
            looks[i * 2] = new Vector4(material == null ? Palette.Rgb(palette.Entity) : ColorOf(scene, palette, material), _hasImage[i] ? 1 : 0);
        }

        _looks ??= factory.CreateStructuredBuffer();
        _looks.UpdateData(looks, looks.Length);
    }

    // The colour of a material belongs to the level; only what has no material looks as the theme says.
    internal Vector3 ColorOf(MapScene scene, Palette palette, string material)
    {
        if (material.Length == 0 || scene.Document == null)
        {
            return Palette.Rgb(palette.Surface);
        }

        if (!_materialColors.TryGetValue(material, out var color))
        {
            // Where images are not drawn the wall has the colour that its image has from far away, and not one that somebody has guessed from its name.
            var image = textures.ColorOf(material);
            _imageColors[material] = image;
            var (r, g, b) = image == null ? materials.ColorOf(scene.Document, material) : materials.TintOf(scene.Document, material);
            color = new Vector3(r, g, b) / 255f * (image is var (red, green, blue) ? new Vector3(red, green, blue) / 255f : Vector3.One);
            _materialColors.Add(material, color);
        }

        return color;
    }

    // Only whether there is one and its size count here. Both come from the file of the material.
    private MaterialImage? ImageOf(string material)
    {
        if (!_materialImages.TryGetValue(material, out var image))
        {
            _materialImages.Add(material, image = textures.ImageOf(material));
        }

        return image;
    }

    public void Dispose()
    {
        foreach (var chunk in _chunks)
        {
            chunk.Dispose();
        }

        _things?.Dispose();
        _grounds.Dispose();
        _shapes.Dispose();
        _looks?.Dispose();
        _solids?.Dispose();
    }

    // An object keeps its place for as long as it exists. Free places are used again by new objects.
    private void Assign(MapScene scene)
    {
        _present.Clear();
        _present.UnionWith(scene.Objects.Where(item => item is { HasGeometry: true, Shape: null, Ground: null }));
        foreach (var gone in _slots.Keys.Where(item => !_present.Contains(item)).ToList())
        {
            var slot = _slots[gone];
            _chunks[slot / ChunkSize].Items[slot % ChunkSize] = null;
            _slots.Remove(gone);
        }

        var free = 0;
        foreach (var item in _present)
        {
            if (_slots.ContainsKey(item))
            {
                continue;
            }

            while (free < _chunks.Count * ChunkSize && _chunks[free / ChunkSize].Items[free % ChunkSize] != null)
            {
                free++;
            }

            if (free == _chunks.Count * ChunkSize)
            {
                _chunks.Add(new Chunk(_chunks.Count * ChunkSize, factory));
            }

            _chunks[free / ChunkSize].Items[free % ChunkSize] = item;
            _slots.Add(item, free);
        }
    }

    private sealed class Chunk(int first, IGraphicsFactory factory) : IDisposable
    {
        private readonly (SceneObject? Item, int Version)[] _filled = new (SceneObject?, int)[ChunkSize];

        public BlockBatch Always
        {
            get;
        } = new(factory);

        public BlockBatch Working
        {
            get;
        } = new(factory);

        public BlockBatch Finished
        {
            get;
        } = new(factory);

        /// <summary>Around everything in it that is not hidden.</summary>
        public LevelBounds? Bounds
        {
            get;
            private set;
        }

        public SceneObject?[] Items
        {
            get;
        } = new SceneObject?[ChunkSize];

        public bool IsChanged()
        {
            for (var i = 0; i < ChunkSize; i++)
            {
                if (!ReferenceEquals(Items[i], _filled[i].Item) || (Items[i]?.Version ?? 0) != _filled[i].Version)
                {
                    return true;
                }
            }

            return false;
        }

        public void Fill(Palette palette, Func<string, Vector3> colorOf, Func<string, MaterialImage?> imageOf, Func<string, int> numberOf)
        {
            Always.Clear();
            Working.Clear();
            Finished.Clear();
            Bounds = null;
            for (var i = 0; i < ChunkSize; i++)
            {
                var item = Items[i];
                _filled[i] = (item, item?.Version ?? 0);
                if (item is { IsHidden: false })
                {
                    LevelGeometry.Add(item.Class == null && item.Kind != LevelObjectKind.Entity ? Always : Working, palette, colorOf, imageOf, numberOf, item, first + i + 1, false);
                    if (item is { Class: not null, IsMark: false })
                    {
                        LevelGeometry.Add(Finished, palette, colorOf, imageOf, numberOf, item, first + i + 1, true);
                    }

                    Bounds = LevelBounds.Union(Bounds, item.DrawnBounds);
                }
            }

            Always.Upload();
            Working.Upload();
            Finished.Upload();
        }

        public void Dispose()
        {
            Always.Dispose();
            Working.Dispose();
            Finished.Dispose();
        }
    }

    /// <summary>One object, with the colours it has while somebody works or those of a finished picture.</summary>
    public void Add(BlockBatch batch, MapScene scene, Palette palette, SceneObject item, int number, bool isFinished)
    {
        Add(batch, palette, material => ColorOf(scene, palette, material), ImageOf, _shapes.NumberOf, item, number, isFinished);
    }

    private static void Add(BlockBatch batch, Palette palette, Func<string, Vector3> colorOf, Func<string, MaterialImage?> imageOf, Func<string, int> numberOf, SceneObject item, int number,
        bool isFinished)
    {
        var isColoured = item.Class != null && !isFinished;
        AddLines(batch.Lines, item, isColoured ? palette.Entity : palette.Wire, 1);
        foreach (var face in item.Faces)
        {
            if (isColoured || face.IsMarker)
            {
                // A door has the colour of entities and not that of its material, so it does not reflect like it either.
                batch.Plain.Add(item, face, null, palette.Entity, number, face.IsMarker ? 0 : numberOf(""));
                continue;
            }

            var image = imageOf(face.Material);
            (image == null ? batch.Plain : batch.Skins).Add(item, face, image, Palette.Packed(colorOf(face.Material)), number, numberOf(face.Material));
        }
    }

    public static void AddLines(LineBatch batch, SceneObject item, float color, float width)
    {
        var (points, edges, soft) = (item.Points, item.Edges, item.SoftEdges);
        for (var i = 0; i < edges.Length; i++)
        {
            var (from, to) = edges[i];
            if (soft?[i] is { } sides)
            {
                batch.Outline(points[from], points[to], sides, color, width);
            }
            else
            {
                batch.Line(points[from], points[to], color, width);
            }
        }
    }

    public static void AddFace(LineBatch batch, SceneObject item, SceneFace face, Vector4 color)
    {
        for (var i = 0; i < face.Triangles.Length; i += 3)
        {
            batch.Triangle(item.Points[face.Corners[face.Triangles[i]]], item.Points[face.Corners[face.Triangles[i + 1]]],
                item.Points[face.Corners[face.Triangles[i + 2]]], color);
        }
    }
}
