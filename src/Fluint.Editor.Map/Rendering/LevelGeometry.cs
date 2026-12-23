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
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The lines and faces of all objects on the graphics card.</summary>
/// <remarks>
///     One buffer per object would mean thousands of draw calls; one buffer for everything would mean copying the whole
///     level whenever a single crate moves. So the objects are packed into chunks, and only a chunk with a changed object
///     in it is copied again. The colours are in there too, so a changed theme copies all of them.
/// </remarks>
internal sealed class LevelGeometry(IGraphicsFactory factory) : IDisposable
{
    public const int ChunkSize = 64;

    private readonly List<Chunk> _chunks = [];
    private readonly HashSet<SceneObject> _present = [];
    private readonly Dictionary<SceneObject, int> _slots = [];
    private int _paletteVersion = -1;
    private int _version = -1;

    /// <summary>How many chunks were copied in total. For measuring and tests.</summary>
    public int Uploads
    {
        get;
        private set;
    }

    public IEnumerable<LineBatch> Batches => _chunks.Select(chunk => chunk.Batch);

    public void Update(MapScene scene, Palette palette)
    {
        var isRecoloured = palette.Version != _paletteVersion;
        if (scene.Version == _version && !isRecoloured)
        {
            return;
        }

        (_version, _paletteVersion) = (scene.Version, palette.Version);
        Assign(scene);
        foreach (var chunk in _chunks)
        {
            if (isRecoloured || chunk.IsChanged())
            {
                chunk.Fill(palette);
                Uploads++;
            }
        }
    }

    public void Dispose()
    {
        foreach (var chunk in _chunks)
        {
            chunk.Batch.Dispose();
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
                _chunks.Add(new Chunk(new LineBatch(factory)));
            }

            _chunks[free / ChunkSize].Items[free % ChunkSize] = item;
            _slots.Add(item, free);
        }
    }

    private sealed class Chunk(LineBatch batch)
    {
        private readonly (SceneObject? Item, int Version)[] _filled = new (SceneObject?, int)[ChunkSize];

        public LineBatch Batch => batch;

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

        public void Fill(Palette palette)
        {
            batch.Clear();
            for (var i = 0; i < ChunkSize; i++)
            {
                var item = Items[i];
                _filled[i] = (item, item?.Version ?? 0);
                if (item is null or { IsHidden: true })
                {
                    continue;
                }

                AddLines(batch, item, item.Class == null ? palette.Wire : palette.Entity, 1);
                foreach (var face in item.Faces)
                {
                    AddFace(batch, item, face, new Vector4(palette.Shade(face.Material, item.Class != null, face.Normal), 1));
                }
            }

            batch.Upload();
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
