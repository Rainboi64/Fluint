//
// ThingBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Vector2 = Fluint.Layer.Mathematics.Vector2;
using Vector3 = Fluint.Layer.Mathematics.Vector3;
using Vector4 = Fluint.Layer.Mathematics.Vector4;

namespace Fluint.Editor.Map.Rendering;

/// <summary>How the faces of a <see cref="Thing" /> get their colour.</summary>
internal enum ThingLook
{
    /// <summary>From their material, in the light of the 3D view.</summary>
    Materials,

    /// <summary>All the same, in that light. For what means something to the game.</summary>
    Shaded,

    /// <summary>All the same, as it is.</summary>
    Plain
}

/// <summary>A shape at a place. Everything that is different between two things with the same shape.</summary>
internal readonly record struct Thing(SceneShape Shape, Pose Pose, uint LineColor, float LineWidth, ThingLook Look, Vector4 Color);

/// <summary>Copies of prefabs and living things, drawn from the shapes in a <see cref="ShapeStore" />.</summary>
/// <remarks>
///     To move something, only its own few numbers have to be sent again. Which blocks a view sees is worked out for every picture:
///     <see cref="Look" /> makes lists of them, sorted by page, and each list is one call that draws its blocks, all with the same number
///     of corners. What a block has too few of comes out as nothing.
/// </remarks>
/// <param name="store">Where the shapes are.</param>
/// <param name="factory">Makes the buffers.</param>
/// <param name="isSeeThrough">Whether the colours of several things mix where they overlap. Then what was added first is drawn first, even if that takes longer.</param>
internal sealed class ThingBatch(ShapeStore store, IGraphicsFactory factory, bool isSeeThrough = false) : IDisposable
{
    private const int NumbersPerThing = 4;

    private readonly PageLists _faceBoxes = new(store.Boxes, isSeeThrough), _faceTriangles = new(store.Triangles, isSeeThrough), _lineBoxes = new(store.Boxes, isSeeThrough),
        _lineEdges = new(store.Edges, isSeeThrough);
    private readonly PageLists _allBoxes = new(store.Boxes, isSeeThrough), _allTriangles = new(store.Triangles, isSeeThrough);
    private readonly Stack<int> _free = [];
    private readonly SortedDictionary<int, (PageLists Boxes, PageLists Triangles)> _images = [];
    private bool _isChanged;
    private IStructuredBuffer? _listBuffer;
    private Vector4[] _numbers = [];
    private Vector4[] _seen = [];
    private IStructuredBuffer? _thingBuffer;
    private readonly List<(Thing Thing, StoredShape Stored, bool IsUsed)> _things = [];

    public int Count => _things.Count - _free.Count;

    /// <summary>Everything in it. For tests.</summary>
    public IEnumerable<Thing> All => _things.Where(item => item.IsUsed).Select(item => item.Thing);

    /// <summary>How many blocks the last <see cref="Look" /> has seen. For measuring and tests.</summary>
    public int Seen
    {
        get;
        private set;
    }

    public int Add(in Thing thing)
    {
        if (!_free.TryPop(out var place))
        {
            place = _things.Count;
            _things.Add(default);
        }

        _things[place] = (thing, store.Take(thing.Shape), true);
        Write(place);
        return place;
    }

    public void Set(int place, in Thing thing)
    {
        var stored = _things[place].Stored;
        if (!ReferenceEquals(stored.Shape, thing.Shape))
        {
            // First the new one: a part that both have need not go away and come back.
            var next = store.Take(thing.Shape);
            store.Drop(stored);
            stored = next;
        }

        _things[place] = (thing, stored, true);
        Write(place);
    }

    public void Remove(int place)
    {
        store.Drop(_things[place].Stored);
        _things[place] = default;
        _free.Push(place);
    }

    public void Clear()
    {
        foreach (var (_, stored, isUsed) in _things)
        {
            if (isUsed)
            {
                store.Drop(stored);
            }
        }

        _things.Clear();
        _free.Clear();
    }

    /// <summary>The numbers of the materials that are drawn as what they are, at least in a finished picture.</summary>
    public void AddMaterials(HashSet<int> materials)
    {
        var shapes = new HashSet<StoredShape>(ReferenceEqualityComparer.Instance);
        foreach (var (thing, stored, isUsed) in _things)
        {
            if (isUsed && thing.Look != ThingLook.Plain && shapes.Add(stored))
            {
                materials.UnionWith(stored.Materials);
            }
        }
    }

    /// <summary>Copies what was changed to the graphics card.</summary>
    public void Upload()
    {
        if (_isChanged && _things.Count > 0)
        {
            _thingBuffer ??= factory.CreateStructuredBuffer();
            _thingBuffer.UpdateData(_numbers, _things.Count * NumbersPerThing);
        }

        _isChanged = false;
    }

    /// <summary>Works out what a view sees. The draw calls after it, for this view, use that.</summary>
    /// <param name="cut">The view.</param>
    /// <param name="hasImage">By number of material: whether it is drawn with an image.</param>
    /// <param name="withFaces">Whether faces are drawn at all.</param>
    /// <param name="fades">Whether short lines far away are not drawn.</param>
    /// <param name="withAll">Whether <see cref="DrawAllFaces" /> will be used.</param>
    /// <param name="withLines">Whether lines are drawn at all.</param>
    /// <param name="isFinished">Whether it is a finished picture, in which <see cref="ThingLook.Shaded" /> is the same as <see cref="ThingLook.Materials" />.</param>
    public void Look(in ViewCut cut, IReadOnlyList<bool> hasImage, bool withFaces, bool fades, bool withAll = false, bool withLines = true, bool isFinished = false)
    {
        Seen = 0;
        foreach (var lists in (PageLists[])[_faceBoxes, _faceTriangles, _allBoxes, _allTriangles, _lineBoxes, _lineEdges])
        {
            lists.Clear();
        }

        foreach (var (boxes, triangles) in _images.Values)
        {
            boxes.Clear();
            triangles.Clear();
        }

        var things = CollectionsMarshal.AsSpan(_things);
        for (var i = 0; i < things.Length; i++)
        {
            ref readonly var item = ref things[i];
            if (!item.IsUsed)
            {
                continue;
            }

            var shape = item.Stored.Shape;
            var pose = item.Thing.Pose;
            var middle = pose.Position + Turned.By(pose.Rotation, shape.Bounds.Center);
            var sees = cut.Sees(middle, shape.Bounds.Size.Length() * 0.5f + 0.01f);
            if (sees < 0)
            {
                continue;
            }

            // Turning the view is only worth it when blocks have to be looked at one by one.
            var radius = shape.Bounds.Size.Length() * 0.5f;
            var canFade = fades && cut.IsFadedAt(middle, radius);
            var own = sees == 0 || canFade ? cut.From(pose) : cut;
            if (sees == 0 && !own.Sees(shape.Bounds.Min, shape.Bounds.Max))
            {
                continue;
            }

            var withImage = 0ul;
            var isItself = item.Thing.Look == ThingLook.Materials || (isFinished && item.Thing.Look == ThingLook.Shaded);
            for (var place = 0; isItself && place < item.Stored.Materials.Length; place++)
            {
                if (hasImage[item.Stored.Materials[place]])
                {
                    withImage |= SceneBlock.BitOf(place);
                }
            }

            if (withFaces)
            {
                AddFaces(shape.BoxBlocks, item.Stored.Boxes, shape.Boxes.Length, item.Stored, i, in own, _faceBoxes, sees > 0, withImage, hasImage);
                AddFaces(shape.TriangleBlocks, item.Stored.Triangles, shape.Triangles.Length, item.Stored, i, in own, _faceTriangles, sees > 0, withImage, hasImage);
            }

            if (withAll)
            {
                AddAll(shape.BoxBlocks, item.Stored.Boxes, shape.Boxes.Length, i, in own, _allBoxes, sees > 0);
                AddAll(shape.TriangleBlocks, item.Stored.Triangles, shape.Triangles.Length, i, in own, _allTriangles, sees > 0);
            }

            if (withLines && (!canFade || !own.HasFaded(shape.Bounds.Min, shape.Bounds.Max, shape.Longest)))
            {
                AddLines(shape.BoxLineBlocks, item.Stored.BoxLines, shape.Boxes.Length, i, in own, _lineBoxes, sees > 0, canFade);
                AddLines(shape.EdgeBlocks, item.Stored.Edges, shape.Edges.Length, i, in own, _lineEdges, sees > 0, canFade);
            }
        }

        var count = 0;
        _faceBoxes.Gather(ref _seen, ref count);
        _faceTriangles.Gather(ref _seen, ref count);
        _allBoxes.Gather(ref _seen, ref count);
        _allTriangles.Gather(ref _seen, ref count);
        _lineBoxes.Gather(ref _seen, ref count);
        _lineEdges.Gather(ref _seen, ref count);
        foreach (var (boxes, triangles) in _images.Values)
        {
            boxes.Gather(ref _seen, ref count);
            triangles.Gather(ref _seen, ref count);
        }

        if (count > 0)
        {
            _listBuffer ??= factory.CreateStructuredBuffer();
            _listBuffer.UpdateData(_seen, count);
        }
    }

    private void AddLines(SceneBlock[] blocks, int[] places, int items, int thing, in ViewCut own, PageLists lines, bool isWhole, bool fades)
    {
        for (var i = 0; i < blocks.Length; i++)
        {
            ref readonly var block = ref blocks[i];
            if ((isWhole || own.Sees(block.Min, block.Max)) && !(fades && own.HasFaded(block.Min, block.Max, block.Longest)))
            {
                Seen++;
                lines.Add(places[i], thing, Math.Min(lines.Pages.Length, items - i * lines.Pages.Length));
            }
        }
    }

    private void AddAll(SceneBlock[] blocks, int[] places, int items, int thing, in ViewCut own, PageLists faces, bool isWhole)
    {
        for (var i = 0; i < blocks.Length; i++)
        {
            ref readonly var block = ref blocks[i];
            if (isWhole || own.Sees(block.Min, block.Max))
            {
                Seen++;
                faces.Add(places[i], thing, Math.Min(faces.Pages.Length, items - i * faces.Pages.Length));
            }
        }
    }

    private void AddFaces(SceneBlock[] blocks, int[] places, int items, StoredShape stored, int thing, in ViewCut own, PageLists faces, bool isWhole, ulong withImage, IReadOnlyList<bool> hasImage)
    {
        for (var i = 0; i < blocks.Length; i++)
        {
            ref readonly var block = ref blocks[i];
            if (!isWhole && !own.Sees(block.Min, block.Max))
            {
                continue;
            }

            Seen++;
            var count = Math.Min(faces.Pages.Length, items - i * faces.Pages.Length);
            if ((block.Materials & ~(withImage & ~SceneBlock.LastBit)) != 0)
            {
                faces.Add(places[i], thing, count);
            }

            for (var left = block.Materials & withImage; left != 0; left &= left - 1)
            {
                var bit = BitOperations.TrailingZeroCount(left);
                // The last bit stands for all from there on.
                for (var place = bit; place < stored.Materials.Length && (place == bit || 1ul << bit == SceneBlock.LastBit); place++)
                {
                    var number = stored.Materials[place];
                    if (!hasImage[number])
                    {
                        continue;
                    }

                    if (!_images.TryGetValue(number, out var lists))
                    {
                        _images.Add(number, lists = (new PageLists(store.Boxes, isSeeThrough), new PageLists(store.Triangles, isSeeThrough)));
                    }

                    (faces == _faceBoxes ? lists.Boxes : lists.Triangles).Add(places[i], thing, count);
                }
            }
        }
    }

    /// <summary>Draws faces, all of them or with <paramref name="material" /> only those with that image.</summary>
    /// <param name="list">Where to.</param>
    /// <param name="boxes">Selects how to draw those that are boxes. What it gives back is told, for every page, the first place in the list.</param>
    /// <param name="others">The same for all others.</param>
    /// <param name="material">The number of a material with an image, or 0 for the faces without one.</param>
    public void DrawFaces(ICommandList list, Func<Action<int>> boxes, Func<Action<int>> others, int material = 0)
    {
        var (first, second) = material == 0 ? (_faceBoxes, _faceTriangles) : _images.GetValueOrDefault(material);
        Draw(list, first, 18, boxes);
        Draw(list, second, 3, others);
    }

    /// <summary>Whether the last <see cref="Look" /> has seen something of a material with an image.</summary>
    public bool Sees(int material)
    {
        return _images.TryGetValue(material, out var lists) && (lists.Boxes.Draws.Count > 0 || lists.Triangles.Draws.Count > 0);
    }

    /// <summary>Draws all faces, with and without an image, like <see cref="DrawFaces" />.</summary>
    public void DrawAllFaces(ICommandList list, Func<Action<int>> boxes, Func<Action<int>> others)
    {
        Draw(list, _allBoxes, 18, boxes);
        Draw(list, _allTriangles, 3, others);
    }

    /// <summary>Whether the last <see cref="Look" /> has seen any lines.</summary>
    public bool SeesLines => _lineBoxes.Draws.Count > 0 || _lineEdges.Draws.Count > 0;

    /// <summary>Draws lines, like <see cref="DrawFaces" />.</summary>
    public void DrawLines(ICommandList list, Func<Action<int>> boxes, Func<Action<int>> others)
    {
        Draw(list, _lineBoxes, 72, boxes);
        Draw(list, _lineEdges, 6, others);
    }

    public void Dispose()
    {
        Clear();
        _listBuffer?.Dispose();
        _thingBuffer?.Dispose();
    }

    private void Draw(ICommandList list, PageLists? lists, int corners, Func<Action<int>> begin)
    {
        if (lists is not { Draws.Count: > 0 })
        {
            return;
        }

        var startAt = begin();
        list.SetStructuredBuffer(_listBuffer, 1);
        list.SetStructuredBuffer(_thingBuffer, 2);
        foreach (var (page, length, first, count) in lists.Draws)
        {
            startAt(first);
            list.SetStructuredBuffer(lists.Pages.BufferOf(page), 0);
            list.DrawInstanced(corners * length, count);
        }

        list.End();
    }

    private void Write(int place)
    {
        var thing = _things[place].Thing;
        var at = place * NumbersPerThing;
        if (at + NumbersPerThing > _numbers.Length)
        {
            Array.Resize(ref _numbers, Math.Max(_numbers.Length * 2, 64 * NumbersPerThing));
        }

        _numbers[at] = new Vector4(thing.Pose.Position, thing.LineColor);
        _numbers[at + 1] = new Vector4(thing.Pose.Rotation.X, thing.Pose.Rotation.Y, thing.Pose.Rotation.Z, thing.Pose.Rotation.W);
        _numbers[at + 2] = thing.Color;
        _numbers[at + 3] = new Vector4(thing.LineWidth, (float)thing.Look, 0, 0);
        _isChanged = true;
    }

    /// <summary>Blocks to draw, by page and by how full they are.</summary>
    /// <remarks>
    ///     All blocks of a draw call have the same number of corners. A small prefab fills only a part of its block, and with
    ///     thousands of copies the rest would be most of the work. So blocks that are at most half or a quarter full have their own calls.
    /// </remarks>
    private sealed class PageLists(PageSet pages, bool keepsOrder)
    {
        private const int Fills = 3;

        private readonly List<List<Vector4>> _byPage = [];

        public PageSet Pages => pages;

        /// <summary>After <see cref="Gather" />: a page, how many things to draw per block, and where the blocks are in the list of all.</summary>
        public List<(int Page, int Length, int First, int Count)> Draws
        {
            get;
        } = [];

        public void Add(int place, int thing, int count)
        {
            var (page, block) = Math.DivRem(place, pages.BlocksInPage);
            while (_byPage.Count < (page + 1) * Fills)
            {
                _byPage.Add([]);
            }

            _byPage[page * Fills + (keepsOrder ? 0 : count * 4 <= pages.Length ? 2 : count * 2 <= pages.Length ? 1 : 0)].Add(new Vector4(block * pages.Length, thing, count, 0));
        }

        public void Clear()
        {
            foreach (var blocks in _byPage)
            {
                blocks.Clear();
            }

            Draws.Clear();
        }

        public void Gather(ref Vector4[] all, ref int count)
        {
            for (var i = 0; i < _byPage.Count; i++)
            {
                var blocks = _byPage[i];
                if (blocks.Count == 0)
                {
                    continue;
                }

                if (count + blocks.Count > all.Length)
                {
                    Array.Resize(ref all, Math.Max(all.Length * 2, count + blocks.Count));
                }

                blocks.CopyTo(all, count);
                Draws.Add((i / Fills, pages.Length >> (i % Fills), count, blocks.Count));
                count += blocks.Count;
            }
        }
    }
}
