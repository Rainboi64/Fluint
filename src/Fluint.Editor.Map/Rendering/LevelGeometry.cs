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
///         Copies, living things and the parts of machines that run are not in chunks. There can be very many of them, and many look the same, so they are in
///         <see cref="Things" />.
///     </para>
/// </remarks>
internal sealed class LevelGeometry(IGraphicsFactory factory, IMaterialPalette materials, MaterialTextures textures) : IDisposable
{
    public const int ChunkSize = 64;

    private readonly List<Chunk> _chunks = [];
    private readonly Dictionary<string, Vector3> _materialColors = [];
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
    private int _version = -1;
    private int _motions = -1;
    private LevelBounds? _still;
    private bool _hasPlain;

    /// <summary>How many chunks were copied in total. For measuring and tests.</summary>
    public int Uploads
    {
        get;
        private set;
    }

    /// <summary>How many times only the places of moving parts were sent.</summary>
    public int Moves
    {
        get;
        private set;
    }

    public IEnumerable<LineBatch> Batches => _chunks.Select(chunk => chunk.Batch);

    /// <summary>The same, but only those that a view may see something of.</summary>
    public IEnumerable<LineBatch> BatchesIn(ViewCut cut)
    {
        return _chunks.Where(chunk => chunk.Bounds is { } box && cut.Sees(box.Min, box.Max)).Select(chunk => chunk.Batch);
    }

    /// <summary>The copies and living things.</summary>
    public ThingBatch Things => _things ??= new ThingBatch(_shapes, factory);

    /// <summary>The shapes of those, and of whatever else is drawn from them.</summary>
    public ShapeStore Shapes => _shapes;

    /// <summary>By number in <see cref="ShapeStore.Materials" />: whether it is drawn with an image.</summary>
    public IReadOnlyList<bool> HasImage => _hasImage;

    /// <summary>The colours of these materials on the graphics card.</summary>
    public IStructuredBuffer? Looks => _looks;

    /// <summary>The number of a material in <see cref="ShapeStore.Materials" />, and its image. No number when no copy and nothing living has it.</summary>
    public (int Number, MaterialImage? Image) ImageFor(string material)
    {
        return (Math.Max(_shapes.Materials.IndexOf(material), 0), ImageOf(material));
    }

    /// <summary>The faces that show an image.</summary>
    public IEnumerable<SkinBatch> Skins => _chunks.Select(chunk => chunk.Skins);

    /// <summary>Like <see cref="BatchesIn" />.</summary>
    public IEnumerable<SkinBatch> SkinsIn(ViewCut cut)
    {
        return _chunks.Where(chunk => chunk.Bounds is { } box && cut.Sees(box.Min, box.Max)).Select(chunk => chunk.Skins);
    }

    /// <summary>The faces without an image, with all that looks want to know. Only there after <see cref="NeedPlain" />.</summary>
    public IEnumerable<SkinBatch> PlainIn(ViewCut cut)
    {
        return _chunks.Where(chunk => chunk.Bounds is { } box && cut.Sees(box.Min, box.Max)).Select(chunk => chunk.Plain);
    }

    /// <summary>Around everything that is drawn, or null when that is nothing.</summary>
    public LevelBounds? Bounds
    {
        get;
        private set;
    }

    /// <summary>From now on <see cref="PlainIn" /> has something. As long as no look asks for it, nothing is calculated for it.</summary>
    public void NeedPlain(MapScene scene, Palette palette)
    {
        if (!_hasPlain)
        {
            _hasPlain = true;
            foreach (var chunk in _chunks)
            {
                chunk.FillPlain(palette, material => ColorOf(scene, palette, material), ImageOf);
            }
        }
    }

    /// <summary>The materials of those faces.</summary>
    public IReadOnlySet<string> SkinMaterials
    {
        get;
        private set;
    } = new SortedSet<string>(StringComparer.Ordinal);

    public void Update(MapScene scene, Palette palette)
    {
        var isRecoloured = palette.Version != _paletteVersion || scene.MaterialVersion != _materialVersion;
        if (scene.Version != _version || isRecoloured)
        {
            Fill(scene, palette, isRecoloured);
        }
        else if (scene.Motions != _motions)
        {
            Move(scene, palette);
        }

        textures.Update(scene.Document, SkinMaterials, isRecoloured);
    }

    // A machine runs: nothing is sent but where its parts are.
    private void Move(MapScene scene, Palette palette)
    {
        _motions = scene.Motions;
        Bounds = _still;
        foreach (var item in scene.Moving)
        {
            if (!_placed.TryGetValue(item, out var known))
            {
                continue; // Hidden, or nothing that can be seen.
            }

            Bounds = LevelBounds.Union(Bounds, item.DrawnBounds);
            if (known.Version != item.Version)
            {
                Things.Set(known.Place, ThingOf(item, palette)!.Value);
                _placed[item] = known with { Version = item.Version };
            }
        }

        Things.Upload();
        Moves++;
    }

    private void Fill(MapScene scene, Palette palette, bool isRecoloured)
    {
        if (isRecoloured)
        {
            _materialColors.Clear();
            _materialImages.Clear();
        }

        (_version, _paletteVersion, _materialVersion, _motions) = (scene.Version, palette.Version, scene.MaterialVersion, scene.Motions);
        Assign(scene);
        foreach (var chunk in _chunks)
        {
            if (isRecoloured || chunk.IsChanged())
            {
                chunk.Fill(palette, material => ColorOf(scene, palette, material), ImageOf);
                if (_hasPlain)
                {
                    chunk.FillPlain(palette, material => ColorOf(scene, palette, material), ImageOf);
                }

                Uploads++;
            }
        }

        (Bounds, _still) = (null, null);
        var moving = scene.Moving.ToHashSet();
        foreach (var item in scene.Objects)
        {
            if (item is { HasGeometry: true, IsHidden: false })
            {
                Bounds = LevelBounds.Union(Bounds, item.DrawnBounds);
                _still = moving.Contains(item) ? _still : LevelBounds.Union(_still, item.DrawnBounds);
            }
        }

        Place(scene, palette, isRecoloured);
        _shapes.Upload();
        Things.Upload();
        UpdateLooks(scene, palette, isRecoloured);
        _shownMaterials.Clear();
        Things.AddMaterials(_shownMaterials);
        SkinMaterials = new SortedSet<string>(Skins.SelectMany(skins => skins.Materials)
            .Concat(_shownMaterials.Where(number => _hasImage[number]).Select(number => _shapes.Materials[number]!)), StringComparer.Ordinal);
    }

    /// <summary>A copy or something living with its usual colours, or null for a block.</summary>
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
        foreach (var item in scene.Objects)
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
        var looks = new Vector4[_shapes.Materials.Count];
        for (var i = 0; i < looks.Length; i++)
        {
            var material = _shapes.Materials[i];
            _hasImage.Add(material != null && ImageOf(material) != null);
            looks[i] = new Vector4(material == null ? Palette.Rgb(palette.Entity) : ColorOf(scene, palette, material), _hasImage[i] ? 1 : 0);
        }

        _looks ??= factory.CreateStructuredBuffer();
        _looks.UpdateData(looks, looks.Length);
    }

    // The colour of a material belongs to the level; only what has no material looks as the theme says.
    private Vector3 ColorOf(MapScene scene, Palette palette, string material)
    {
        if (material.Length == 0 || scene.Document == null)
        {
            return Palette.Rgb(palette.Surface);
        }

        if (!_materialColors.TryGetValue(material, out var color))
        {
            var (r, g, b) = materials.ColorOf(scene.Document, material);
            _materialColors.Add(material, color = new Vector3(r, g, b) / 255f);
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
            chunk.Batch.Dispose();
            chunk.Skins.Dispose();
            chunk.Plain.Dispose();
        }

        _things?.Dispose();
        _shapes.Dispose();
        _looks?.Dispose();
    }

    // An object keeps its place for as long as it exists. Free places are used again by new objects.
    private void Assign(MapScene scene)
    {
        _present.Clear();
        _present.UnionWith(scene.Objects.Where(item => item is { HasGeometry: true, Shape: null }));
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
                _chunks.Add(new Chunk(_chunks.Count * ChunkSize, new LineBatch(factory), new SkinBatch(factory), new SkinBatch(factory)));
            }

            _chunks[free / ChunkSize].Items[free % ChunkSize] = item;
            _slots.Add(item, free);
        }
    }

    private sealed class Chunk(int first, LineBatch batch, SkinBatch skins, SkinBatch plain)
    {
        private readonly (SceneObject? Item, int Version)[] _filled = new (SceneObject?, int)[ChunkSize];

        public LineBatch Batch => batch;

        /// <summary>Around everything in it that is not hidden.</summary>
        public LevelBounds? Bounds
        {
            get;
            private set;
        }

        public SkinBatch Skins => skins;

        public SkinBatch Plain => plain;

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

        public void Fill(Palette palette, Func<string, Vector3> colorOf, Func<string, MaterialImage?> imageOf)
        {
            batch.Clear();
            skins.Clear();
            Bounds = null;
            for (var i = 0; i < ChunkSize; i++)
            {
                var item = Items[i];
                _filled[i] = (item, item?.Version ?? 0);
                if (item is { IsHidden: false })
                {
                    Add(batch, skins, palette, colorOf, imageOf, item, first + i + 1);
                    Bounds = LevelBounds.Union(Bounds, item.DrawnBounds);
                }
            }

            batch.Upload();
            skins.Upload();
        }

        public void FillPlain(Palette palette, Func<string, Vector3> colorOf, Func<string, MaterialImage?> imageOf)
        {
            plain.Clear();
            for (var i = 0; i < ChunkSize; i++)
            {
                if (Items[i] is { IsHidden: false } item)
                {
                    AddPlain(plain, palette, colorOf, imageOf, item, first + i + 1);
                }
            }

            plain.Upload();
        }
    }

    /// <summary>One object with its usual colours.</summary>
    public void Add(LineBatch batch, SkinBatch skins, SkinBatch plain, MapScene scene, Palette palette, SceneObject item, int number)
    {
        Add(batch, skins, palette, material => ColorOf(scene, palette, material), ImageOf, item, number);
        AddPlain(plain, palette, material => ColorOf(scene, palette, material), ImageOf, item, number);
    }

    private static void AddPlain(SkinBatch plain, Palette palette, Func<string, Vector3> colorOf, Func<string, MaterialImage?> imageOf, SceneObject item, int number)
    {
        foreach (var face in item.Faces)
        {
            var isEntity = item.Class != null || face.IsMarker;
            if (isEntity || imageOf(face.Material) == null)
            {
                plain.Add(item, face, null, isEntity ? palette.Entity : Palette.Packed(colorOf(face.Material)), number);
            }
        }
    }

    private static void Add(LineBatch batch, SkinBatch skins, Palette palette, Func<string, Vector3> colorOf, Func<string, MaterialImage?> imageOf, SceneObject item, int number)
    {
        AddLines(batch, item, item.Class == null ? palette.Wire : palette.Entity, 1);
        foreach (var face in item.Faces)
        {
            if (item.Class == null && !face.IsMarker && imageOf(face.Material) is { } image)
            {
                skins.Add(item, face, image, Palette.Packed(colorOf(face.Material)), number);
                continue;
            }

            var color = item.Class != null || face.IsMarker ? Palette.Rgb(palette.Entity) : colorOf(face.Material);
            AddFace(batch, item, face, new Vector4(Palette.Shade(color, face.Normal), 1));
        }
    }

    public static void AddLines(LineBatch batch, SceneObject item, float color, float width)
    {
        foreach (var (from, to) in item.Edges)
        {
            batch.Line(item.Points[from], item.Points[to], color, width);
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
