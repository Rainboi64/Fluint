//
// BoxTree.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>A box along the axes.</summary>
internal readonly record struct TreeBox(Vector3 Min, Vector3 Max)
{
    public static readonly TreeBox None = new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));

    public TreeBox With(TreeBox other)
    {
        return new TreeBox(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
    }

    /// <summary>Half of its surface, which says how likely a ray meets it.</summary>
    public float Area
    {
        get
        {
            var size = Max - Min;
            return size.X * size.Y + size.Y * size.Z + size.Z * size.X;
        }
    }
}

/// <summary>Boxes in boxes in boxes, so that a ray asks a few of them instead of all.</summary>
/// <remarks>
///     Built at once it is cut where the boxes on both sides are smallest for how many there are (Wald, "On fast Construction of SAH-based Bounding Volume
///     Hierarchies", 2007). Afterwards single boxes come, go and move (as in Catto's tree for Box2D), which changes only what is above them.
///     <para>
///         Something that is counted from 0 on is inside of the tree and has two others below it; below 0 is <c>~i</c> of box i.
///         It never gets deeper than what the shader can remember on its way. When it would, <see cref="IsTooDeep" /> asks to have it built again.
///     </para>
/// </remarks>
internal sealed class BoxTree
{
    /// <summary>The one that has nothing above it.</summary>
    public const int NoParent = int.MinValue;

    private const int Buckets = 12;

    private readonly int _levels;
    private readonly List<Leaf> _leaves = [];
    private readonly Stack<int> _freeLeaves = [];
    private readonly List<Inner> _inner = [];
    private readonly Stack<int> _freeInner = [];

    /// <param name="levels">How deep it may be at most.</param>
    public BoxTree(int levels)
    {
        _levels = levels;
    }

    /// <summary>What is at the top, or <see cref="NoParent" /> when there is nothing.</summary>
    public int Root
    {
        get;
        private set;
    } = NoParent;

    /// <summary>How many places there are for what is inside, used or not.</summary>
    public int Places => _inner.Count;

    /// <summary>What is inside and has changed since somebody has emptied this.</summary>
    public HashSet<int> Changed
    {
        get;
    } = [];

    public int Depth => Root == NoParent ? 0 : DepthOf(Root);

    public bool IsTooDeep => Depth > _levels;

    public TreeBox BoxOf(int node)
    {
        return node < 0 ? _leaves[~node].Box : _inner[node].Box;
    }

    public (int Left, int Right) Below(int node)
    {
        return (_inner[node].Left, _inner[node].Right);
    }

    /// <summary>Throws away what is there and builds a tree of all these. Box i of them has the number i.</summary>
    public void Build(ReadOnlySpan<TreeBox> boxes)
    {
        _leaves.Clear();
        _freeLeaves.Clear();
        _inner.Clear();
        _freeInner.Clear();
        Changed.Clear();
        var order = new int[boxes.Length];
        for (var i = 0; i < boxes.Length; i++)
        {
            order[i] = i;
            _leaves.Add(new Leaf(boxes[i], NoParent));
        }

        Root = boxes.Length == 0 ? NoParent : Build(order, _levels, NoParent);
    }

    public int Add(TreeBox box)
    {
        var leaf = _freeLeaves.Count > 0 ? _freeLeaves.Pop() : _leaves.Count;
        if (leaf == _leaves.Count)
        {
            _leaves.Add(default);
        }

        _leaves[leaf] = new Leaf(box, NoParent);
        if (Root == NoParent)
        {
            Root = ~leaf;
            return leaf;
        }

        // Down to where one box around both makes everything above it grow the least.
        var node = Root;
        while (node >= 0)
        {
            var here = _inner[node];
            var whole = here.Box.With(box).Area;
            var together = 2 * whole;
            var grown = 2 * (whole - here.Box.Area);
            var (left, right) = (CostOf(here.Left), CostOf(here.Right));
            if (together < left && together < right)
            {
                break;
            }

            node = left < right ? here.Left : here.Right;
            continue;

            float CostOf(int child)
            {
                var own = BoxOf(child);
                var with = own.With(box).Area;
                return grown + (child < 0 ? with : with - own.Area);
            }
        }

        var above = ParentOf(node);
        var added = NewInner(new Inner(BoxOf(node).With(box), above, node, ~leaf));
        SetParent(node, added);
        SetParent(~leaf, added);
        Replace(above, node, added);
        Fit(above);
        return leaf;
    }

    public void Remove(int leaf)
    {
        var parent = _leaves[leaf].Parent;
        _freeLeaves.Push(leaf);
        _leaves[leaf] = default;
        if (parent == NoParent)
        {
            Root = NoParent;
            return;
        }

        var gone = _inner[parent];
        var other = gone.Left == ~leaf ? gone.Right : gone.Left;
        SetParent(other, gone.Parent);
        Replace(gone.Parent, parent, other);
        _freeInner.Push(parent);
        Changed.Remove(parent);
        Fit(gone.Parent);
    }

    /// <summary>The number stays the same.</summary>
    public void Move(int leaf, TreeBox box)
    {
        if (_leaves[leaf].Box == box)
        {
            return;
        }

        Remove(leaf);
        Add(box); // It takes the place that has just become free.
    }

    private int Build(Span<int> items, int levels, int parent)
    {
        if (items.Length == 1)
        {
            _leaves[items[0]] = _leaves[items[0]] with { Parent = parent };
            return ~items[0];
        }

        var node = NewInner(new Inner(TreeBox.None, parent, 0, 0));
        var (around, middles) = (TreeBox.None, TreeBox.None);
        foreach (var item in items)
        {
            var box = _leaves[item].Box;
            around = around.With(box);
            middles = middles.With(new TreeBox(Middle(box), Middle(box)));
        }

        // Halves are always possible in the levels that are left. Anything else only while it is, too.
        var most = levels >= 31 ? int.MaxValue : 1 << Math.Max(levels - 1, 0);
        var cut = Cut(items, middles);
        if (cut == 0 || Math.Max(cut, items.Length - cut) > most)
        {
            var size = middles.Max - middles.Min;
            var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
            items.Sort((a, b) => Middle(_leaves[a].Box)[axis].CompareTo(Middle(_leaves[b].Box)[axis]));
            cut = items.Length / 2;
        }

        var left = Build(items[..cut], levels - 1, node);
        var right = Build(items[cut..], levels - 1, node);
        _inner[node] = new Inner(around, parent, left, right);
        return node;
    }

    // Brings those before the best cut to the front, and says how many. 0 when all of them are at the same place.
    private int Cut(Span<int> items, TreeBox middles)
    {
        if (items.Length < 3)
        {
            return 0;
        }

        var (best, bestAxis, bestCut) = (float.MaxValue, -1, 0);
        Span<int> counts = stackalloc int[Buckets];
        Span<TreeBox> boxes = stackalloc TreeBox[Buckets];
        Span<float> after = stackalloc float[Buckets];
        for (var axis = 0; axis < 3; axis++)
        {
            if (middles.Max[axis] - middles.Min[axis] < 1e-6f)
            {
                continue;
            }

            counts.Clear();
            boxes.Fill(TreeBox.None);
            foreach (var item in items)
            {
                var box = _leaves[item].Box;
                var bucket = BucketOf(box, middles, axis);
                counts[bucket]++;
                boxes[bucket] = boxes[bucket].With(box);
            }

            var (sum, count) = (TreeBox.None, 0);
            for (var i = Buckets - 1; i > 0; i--)
            {
                (sum, count) = (sum.With(boxes[i]), count + counts[i]);
                after[i] = count == 0 ? 0 : sum.Area * count;
            }

            (sum, count) = (TreeBox.None, 0);
            for (var i = 1; i < Buckets; i++)
            {
                (sum, count) = (sum.With(boxes[i - 1]), count + counts[i - 1]);
                if (count == 0 || count == items.Length)
                {
                    continue;
                }

                var cost = sum.Area * count + after[i];
                if (cost < best)
                {
                    (best, bestAxis, bestCut) = (cost, axis, i);
                }
            }
        }

        if (bestAxis < 0)
        {
            return 0;
        }

        var front = 0;
        for (var i = 0; i < items.Length; i++)
        {
            if (BucketOf(_leaves[items[i]].Box, middles, bestAxis) < bestCut)
            {
                (items[front], items[i]) = (items[i], items[front]);
                front++;
            }
        }

        return front;
    }

    private static int BucketOf(TreeBox box, TreeBox middles, int axis)
    {
        return Math.Min((int)((Middle(box)[axis] - middles.Min[axis]) / (middles.Max[axis] - middles.Min[axis]) * Buckets), Buckets - 1);
    }

    private static Vector3 Middle(TreeBox box)
    {
        return (box.Min + box.Max) * 0.5f;
    }

    private int NewInner(Inner inner)
    {
        var place = _freeInner.Count > 0 ? _freeInner.Pop() : _inner.Count;
        if (place == _inner.Count)
        {
            _inner.Add(inner);
        }

        _inner[place] = inner;
        Changed.Add(place);
        return place;
    }

    private int ParentOf(int node)
    {
        return node < 0 ? _leaves[~node].Parent : _inner[node].Parent;
    }

    private void SetParent(int node, int parent)
    {
        if (node < 0)
        {
            _leaves[~node] = _leaves[~node] with { Parent = parent };
        }
        else
        {
            _inner[node] = _inner[node] with { Parent = parent };
        }
    }

    private void Replace(int parent, int old, int now)
    {
        if (parent == NoParent)
        {
            Root = now;
            return;
        }

        var above = _inner[parent];
        _inner[parent] = above.Left == old ? above with { Left = now } : above with { Right = now };
        Changed.Add(parent);
    }

    // What is above something that has changed, up to where nothing changes any more. Whoever has a box in it as a child has to know about it too.
    private void Fit(int node)
    {
        while (node != NoParent)
        {
            var here = _inner[node];
            var box = BoxOf(here.Left).With(BoxOf(here.Right));
            Changed.Add(node);
            if (box == here.Box)
            {
                return;
            }

            _inner[node] = here with { Box = box };
            node = here.Parent;
        }
    }

    private int DepthOf(int node)
    {
        return node < 0 ? 0 : 1 + Math.Max(DepthOf(_inner[node].Left), DepthOf(_inner[node].Right));
    }

    private readonly record struct Leaf(TreeBox Box, int Parent);

    private readonly record struct Inner(TreeBox Box, int Parent, int Left, int Right);
}
