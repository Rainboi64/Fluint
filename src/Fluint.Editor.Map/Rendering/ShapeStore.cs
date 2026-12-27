//
// ShapeStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The shapes of prefabs on the graphics card, each once, however many copies have it.</summary>
/// <remarks>
///     The blocks of a <see cref="SceneShape" /> are put into pages wherever there is room. A page is copied as a whole when
///     something in it changed, so it is small enough for that to be quick, and large enough that a million boxes need only a few
///     dozen draw calls. A page that nothing is in any more is given back.
/// </remarks>
internal sealed class ShapeStore(IGraphicsFactory factory) : IDisposable
{
    private readonly Dictionary<string, int> _materials = new(StringComparer.Ordinal);
    private readonly Dictionary<SceneShape, StoredShape> _shapes = [];

    public PageSet Boxes { get; } = new(factory, SceneShape.BoxesInBlock, 4);

    public PageSet Triangles { get; } = new(factory, SceneShape.TrianglesInBlock, 5);

    public PageSet Edges { get; } = new(factory, SceneShape.EdgesInBlock, 3);

    /// <summary>Every material that a shape or a block had, by number. Number 0 is no material but the diamonds of entities.</summary>
    public List<string?> Materials { get; } = [null];

    /// <summary>How many different shapes there are. For tests.</summary>
    public int Count => _shapes.Count;

    public StoredShape Take(SceneShape shape)
    {
        if (!_shapes.TryGetValue(shape, out var stored))
        {
            var materials = Array.ConvertAll(shape.Materials, NumberOf);
            var boxes = Boxes.Add(shape.Boxes, Look);
            _shapes.Add(shape, stored = new StoredShape(shape, boxes, shape.BoxLines == shape.Boxes ? boxes : Boxes.Add(shape.BoxLines),
                Triangles.Add(shape.Triangles, Look),
                Edges.Add(shape.Edges), materials));

            // Neighbours mostly have the same material, so it is seldom calculated.
            void Look(Span<Vector4> block, int entries)
            {
                var (before, after) = (float.NaN, 0f);
                for (var i = 0; i < block.Length; i += entries)
                {
                    ref var look = ref block[i].W;
                    if (look != before)
                    {
                        var place = (int)MathF.Floor(look / SceneBox.Flags);
                        (before, after) = (look, place < 0 ? 0 : look + (materials[place] - place) * SceneBox.Flags);
                    }

                    look = after;
                }
            }
        }

        stored.Users++;
        return stored;
    }

    public void Drop(StoredShape stored)
    {
        if (--stored.Users > 0)
        {
            return;
        }

        _shapes.Remove(stored.Shape);
        Boxes.Remove(stored.Boxes);
        if (stored.BoxLines != stored.Boxes)
        {
            Boxes.Remove(stored.BoxLines);
        }

        Triangles.Remove(stored.Triangles);
        Edges.Remove(stored.Edges);
    }

    /// <summary>Copies what is new to the graphics card.</summary>
    public void Upload()
    {
        Boxes.Upload();
        Triangles.Upload();
        Edges.Upload();
    }

    public void Dispose()
    {
        Boxes.Dispose();
        Triangles.Dispose();
        Edges.Dispose();
    }

    /// <summary>The place of a material in <see cref="Materials" />. It gets one when it has none.</summary>
    public int NumberOf(string material)
    {
        if (!_materials.TryGetValue(material, out var number))
        {
            _materials.Add(material, number = Materials.Count);
            Materials.Add(material);
        }

        return number;
    }
}

/// <summary>A shape and the places of its blocks in the pages.</summary>
/// <param name="Materials">The numbers of its materials, in its own order.</param>
internal sealed record StoredShape(SceneShape Shape, int[] Boxes, int[] BoxLines, int[] Triangles, int[] Edges, int[] Materials)
{
    public int Users;
}

/// <summary>Blocks of one kind of thing, in pages on the graphics card.</summary>
/// <param name="factory">Makes the buffers.</param>
/// <param name="length">Things in a block.</param>
/// <param name="entries">Entries of four numbers for one thing.</param>
internal sealed class PageSet(IGraphicsFactory factory, int length, int entries) : IDisposable
{
    /// <summary>Changes the things of one block after they were copied into it.</summary>
    public delegate void Change(Span<Vector4> block, int entries);

    // OpenGL promises only that many entries in a buffer.
    private const int MostEntries = 65536;

    private readonly SortedSet<int> _free = [];
    private readonly List<Page?> _pages = [];

    /// <summary>Blocks in a page. A place is the number of the page times this, plus the place in the page.</summary>
    public int BlocksInPage { get; } = MostEntries / (length * entries);

    /// <summary>Things in a block.</summary>
    public int Length => length;

    public int Pages => _pages.Count;

    /// <summary>How many pages were copied in total. For measuring and tests.</summary>
    public int Uploads { get; private set; }

    public IStructuredBuffer BufferOf(int page)
    {
        return _pages[page]!.Buffer;
    }

    /// <summary>Puts a list into blocks. The last one can have room left.</summary>
    /// <returns>Their places.</returns>
    public int[] Add<T>(T[] items, Change? change = null) where T : unmanaged
    {
        var places = new int[(items.Length + length - 1) / length];
        for (var i = 0; i < places.Length; i++)
        {
            if (_free.Count == 0)
            {
                AddPage();
            }

            var place = places[i] = _free.Min; // The first ones, so that pages at the end get empty.
            _free.Remove(place);
            var page = _pages[place / BlocksInPage]!;
            page.Used++;
            page.IsChanged = true;
            var from = MemoryMarshal.Cast<T, Vector4>(items.AsSpan(i * length, Math.Min(length, items.Length - i * length)));
            var to = page.Entries.AsSpan(place % BlocksInPage * length * entries, from.Length);
            from.CopyTo(to);
            change?.Invoke(to, entries);
        }

        return places;
    }

    public void Remove(int[] places)
    {
        foreach (var place in places)
        {
            _free.Add(place);
            var page = _pages[place / BlocksInPage]!;
            if (--page.Used == 0)
            {
                page.Buffer.Dispose();
                _pages[place / BlocksInPage] = null;
                for (var i = 0; i < BlocksInPage; i++)
                {
                    _free.Remove(place / BlocksInPage * BlocksInPage + i);
                }
            }
        }

        while (_pages.Count > 0 && _pages[^1] == null)
        {
            _pages.RemoveAt(_pages.Count - 1);
        }
    }

    public void Upload()
    {
        foreach (var page in _pages)
        {
            if (page is { IsChanged: true })
            {
                page.IsChanged = false;
                page.Buffer.UpdateData(page.Entries, page.Entries.Length);
                Uploads++;
            }
        }
    }

    public void Dispose()
    {
        foreach (var page in _pages)
        {
            page?.Buffer.Dispose();
        }

        _pages.Clear();
    }

    private void AddPage()
    {
        var number = _pages.IndexOf(null);
        if (number < 0)
        {
            number = _pages.Count;
            _pages.Add(null);
        }

        _pages[number] = new Page(factory.CreateStructuredBuffer(), new Vector4[BlocksInPage * length * entries]);
        for (var i = 0; i < BlocksInPage; i++)
        {
            _free.Add(number * BlocksInPage + i);
        }
    }

    private sealed class Page(IStructuredBuffer buffer, Vector4[] entries)
    {
        public bool IsChanged;
        public int Used;

        public IStructuredBuffer Buffer => buffer;

        public Vector4[] Entries => entries;
    }
}
