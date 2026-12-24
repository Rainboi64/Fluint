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
/// </remarks>
internal sealed class LevelGeometry(IGraphicsFactory factory, IMaterialPalette materials, MaterialTextures textures) : IDisposable
{
    public const int ChunkSize = 64;

    private readonly List<Chunk> _chunks = [];
    private readonly Dictionary<string, Vector3> _materialColors = [];
    private readonly Dictionary<string, MaterialImage?> _materialImages = [];
    private readonly HashSet<SceneObject> _present = [];
    private readonly Dictionary<SceneObject, int> _slots = [];
    private int _materialVersion = -1;
    private int _paletteVersion = -1;
    private int _version = -1;

    /// <summary>How many chunks were copied in total. For measuring and tests.</summary>
    public int Uploads
    {
        get;
        private set;
    }

    public IEnumerable<LineBatch> Batches => _chunks.Select(chunk => chunk.Batch);

    /// <summary>The faces that show an image.</summary>
    public IEnumerable<SkinBatch> Skins => _chunks.Select(chunk => chunk.Skins);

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

        textures.Update(scene.Document, SkinMaterials, isRecoloured);
    }

    private void Fill(MapScene scene, Palette palette, bool isRecoloured)
    {
        if (isRecoloured)
        {
            _materialColors.Clear();
            _materialImages.Clear();
        }

        (_version, _paletteVersion, _materialVersion) = (scene.Version, palette.Version, scene.MaterialVersion);
        Assign(scene);
        foreach (var chunk in _chunks)
        {
            if (isRecoloured || chunk.IsChanged())
            {
                chunk.Fill(palette, material => ColorOf(scene, palette, material), ImageOf);
                Uploads++;
            }
        }

        SkinMaterials = new SortedSet<string>(Skins.SelectMany(skins => skins.Materials), StringComparer.Ordinal);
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
        }
    }

    // An object keeps its place for as long as it exists. Free places are used again by new objects.
    private void Assign(MapScene scene)
    {
        _present.Clear();
        _present.UnionWith(scene.Objects.Where(item => item.HasGeometry));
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
                _chunks.Add(new Chunk(new LineBatch(factory), new SkinBatch(factory)));
            }

            _chunks[free / ChunkSize].Items[free % ChunkSize] = item;
            _slots.Add(item, free);
        }
    }

    private sealed class Chunk(LineBatch batch, SkinBatch skins)
    {
        private readonly (SceneObject? Item, int Version)[] _filled = new (SceneObject?, int)[ChunkSize];

        public LineBatch Batch => batch;

        public SkinBatch Skins => skins;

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
            for (var i = 0; i < ChunkSize; i++)
            {
                var item = Items[i];
                _filled[i] = (item, item?.Version ?? 0);
                if (item is { IsHidden: false })
                {
                    Add(batch, skins, palette, colorOf, imageOf, item);
                }
            }

            batch.Upload();
            skins.Upload();
        }
    }

    /// <summary>One object with its usual colours.</summary>
    public void Add(LineBatch batch, SkinBatch skins, MapScene scene, Palette palette, SceneObject item)
    {
        Add(batch, skins, palette, material => ColorOf(scene, palette, material), ImageOf, item);
    }

    private static void Add(LineBatch batch, SkinBatch skins, Palette palette, Func<string, Vector3> colorOf, Func<string, MaterialImage?> imageOf, SceneObject item)
    {
        AddLines(batch, item, item.Class == null ? palette.Wire : palette.Entity, 1);
        foreach (var face in item.Faces)
        {
            if (item.Class == null && !face.IsMarker && imageOf(face.Material) is { } image)
            {
                skins.Add(item, face, image);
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
