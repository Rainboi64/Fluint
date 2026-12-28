//
// SolidTree.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>All solids of the level on the graphics card, so that a shader can follow a ray and find exactly what it meets.</summary>
/// <remarks>
///     Every <see cref="SolidForm" /> is there once. Over all things that have one is a <see cref="BoxTree" />, and what it leads to says where the thing is and
///     which form it has. When a block changes, only its own numbers and those of the boxes around it are copied again.
///     <para>
///         Two things follow from what the shader can remember on its way: a form and the tree over all things may only be so deep, see <see cref="Levels" />.
///     </para>
/// </remarks>
internal sealed class SolidTree(IGraphicsFactory factory) : IDisposable
{
    /// <summary>How deep the tree over all things may be.</summary>
    public const int Levels = 26;

    /// <summary>So many numbers, four each, are in a row of the texture.</summary>
    public const int Wide = 1024;

    /// <summary>So many places can get their light within a few seconds, and so many bytes all of it together may need.</summary>
    public const int MostPlaces = 160_000, MostBytes = 40_000_000;

    // What a place needs in the two pictures of FaceLight, which are a quarter larger than they have to be.
    private const int BytesOfPlace = 20;

    // How far places are apart, from a level with little in it to one with very much.
    private static readonly float[] Spacings = [0.5f, 0.75f, 1, 1.5f, 2, 3, 4, 6, 8];

    // Building all of it at once is quicker than changing this part of it one by one, and a better tree.
    private const float Much = 0.2f;

    private readonly Dictionary<object, Known> _forms = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SceneObject, SolidThing> _things = [];
    private readonly Dictionary<SceneObject, (SolidForm Form, int First)> _before = [];
    private readonly List<SolidThing?> _byLeaf = [];

    // Forms that are made already, for places so far apart, but not in it yet, and those from before places had to be further apart.
    private Dictionary<object, (SolidForm Form, int Version)> _ready = new(ReferenceEqualityComparer.Instance);
    private Dictionary<object, (SolidForm Form, int Version)> _nearer = new(ReferenceEqualityComparer.Instance);
    private int _readySpacing;
    private readonly SortedSet<int> _rows = [];
    private Rooms _rooms = new(1);
    private Rooms _places = new();
    private Vector4[] _numbers = [];
    private BoxTree _tree = new(Levels);
    private (int At, int Length) _nodes;
    private int _clock, _spacing;
    private ITexture? _texture;
    private int _high;

    /// <summary>Null until there is something in it.</summary>
    public TextureView? View => _texture?.View;

    /// <summary>How many places know their light, at most, and how far apart they are.</summary>
    public int Places => _places.End;

    public float Spacing => Spacings[_spacing];

    /// <summary>Whether so much is in the level that it is not worth it, even with places far apart.</summary>
    public bool IsTooMuch => _spacing == Spacings.Length - 1 && Excess > 1;

    /// <summary>Everything that has a form now.</summary>
    public IReadOnlyCollection<SolidThing> Things => _things.Values;

    /// <summary>Goes up when a solid has come, gone, moved or become another one.</summary>
    public int Version
    {
        get;
        private set;
    }

    // How much more there is than there may be, below 1 when it fits.
    private float Excess => ExcessOf(_places.Used, _rooms.Used);

    /// <summary>What it needs on the graphics card, in bytes.</summary>
    public long Bytes => (long)_numbers.Length * 16;

    /// <summary>How many rows were copied in all. For measuring and tests.</summary>
    public long Copied
    {
        get;
        private set;
    }

    /// <summary>The numbers as the shader reads them. For tests.</summary>
    public ReadOnlySpan<Vector4> Numbers => _numbers;

    /// <summary>Makes the forms of what is new, as far as there is time. What is large would hold up the picture otherwise.</summary>
    /// <param name="shown">As for <see cref="Update" />.</param>
    /// <param name="lookOf">What a material is like.</param>
    /// <param name="isRecoloured">Whether that says something else than before.</param>
    /// <param name="budget">After so long it is enough for now. One form is always made.</param>
    /// <returns>Whether <see cref="Update" /> has nothing large to do any more. Until then it had better wait.</returns>
    public bool Prepare(IEnumerable<SceneObject> shown, Func<string, SolidLook> lookOf, bool isRecoloured, TimeSpan budget)
    {
        var (start, isMade) = (Stopwatch.GetTimestamp(), false);
        if (isRecoloured)
        {
            foreach (var forms in (Dictionary<object, (SolidForm Form, int Version)>[])[_ready, _nearer])
            {
                foreach (var (key, (form, _)) in forms.Where(one => !one.Value.Form.LooksAsBefore(lookOf)).ToList())
                {
                    if (!form.Recolor(lookOf))
                    {
                        forms.Remove(key);
                    }
                }
            }
        }

        if (_readySpacing == _spacing && !shown.Any(item => IsSolid(item) && IsNew(item)))
        {
            return true;
        }

        var solids = shown.Where(IsSolid).ToList();
        while (true)
        {
            // How much there will be. As soon as it is too much, places are further apart, and what is there gets others too.
            var isAnew = _readySpacing != _spacing;
            var (places, numbers) = isAnew ? (0, 0) : (_places.Used, _rooms.Used);
            var excess = 0f;
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var item in solids)
            {
                var (key, version) = KeyOf(item);
                if (!isAnew && !IsNew(item))
                {
                    continue;
                }

                if (!_ready.TryGetValue(key, out var ready) || ready.Version != version)
                {
                    if (isMade && Stopwatch.GetElapsedTime(start) >= budget)
                    {
                        return false;
                    }

                    var form = _nearer.TryGetValue(key, out var nearer) && nearer.Version == version ? nearer.Form.With(Spacings[_readySpacing]) : SolidForm.Of(item, lookOf, Spacings[_readySpacing]);
                    _ready[key] = ready = (form, version);
                    isMade = true;
                }

                places += ready.Form.Places;
                numbers += seen.Add(key) ? ready.Form.Numbers.Length : 0;
                excess = ExcessOf(places, numbers);
                if (excess > 1 && _readySpacing < Spacings.Length - 1)
                {
                    break;
                }
            }

            if (excess <= 1 || _readySpacing == Spacings.Length - 1)
            {
                return true;
            }

            _readySpacing = Further(_readySpacing, excess);
            foreach (var (key, one) in _ready)
            {
                _nearer[key] = one;
            }

            _ready.Clear();
        }

        bool IsNew(SceneObject item)
        {
            return !_things.ContainsKey(item) && !(KeyOf(item) is var (key, version) && _forms.TryGetValue(key, out var known) && known.Version == version);
        }
    }

    /// <summary>Follows the level.</summary>
    /// <param name="shown">Everything in it. Marks, what is hidden and what one can see through are left out.</param>
    /// <param name="lookOf">What a material is like.</param>
    /// <param name="isRecoloured">Whether that says something else than before.</param>
    /// <returns>What has changed: around where it was and where it is now.</returns>
    public IReadOnlyList<TreeBox> Update(IEnumerable<SceneObject> shown, Func<string, SolidLook> lookOf, bool isRecoloured)
    {
        if (_readySpacing != _spacing)
        {
            Respace(_readySpacing);
        }

        var changed = Follow(shown, lookOf, isRecoloured);
        while (changed.Count > 0 && Next() is var next && next != _spacing)
        {
            var before = _spacing;
            Respace(next);
            Follow(shown, lookOf, false);
            if (next < before)
            {
                break;
            }
        }

        _before.Clear();
        (_ready, _nearer) = (new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));
        _readySpacing = _spacing;
        if (changed.Count > 0)
        {
            Upload();
        }

        return changed;
    }

    private static float ExcessOf(int places, int numbers)
    {
        return Math.Max((float)places / MostPlaces, (((float)numbers * 16) + ((float)places * BytesOfPlace)) / MostBytes);
    }

    // Between a net, where twice as far apart is a quarter, and what is as much as before however far apart.
    private static int Further(int spacing, float excess)
    {
        var wanted = Spacings[spacing] * MathF.Pow(excess, 0.5f);
        var next = Array.FindIndex(Spacings, one => one >= wanted);
        return next < 0 ? Spacings.Length - 1 : Math.Max(next, Math.Min(spacing + 1, Spacings.Length - 1));
    }

    private static bool IsSolid(SceneObject item)
    {
        return item is { HasGeometry: true, IsHidden: false, IsMark: false };
    }

    // Copies share a form, and it stays the same wherever they are.
    private static (object Key, int Version) KeyOf(SceneObject item)
    {
        return item.Shape == null ? (item, item.Version) : (item.Shape, 0);
    }

    // Everything gets other places, so it is begun anew. Only the light goes on.
    private void Respace(int spacing)
    {
        _spacing = spacing;
        foreach (var thing in _things.Values.Where(thing => thing.Lit != null))
        {
            _before[thing.Item] = thing.Lit!.Value;
        }

        _forms.Clear();
        _things.Clear();
        _byLeaf.Clear();
        _rows.Clear();
        (_rooms, _places, _numbers, _tree, _nodes) = (new Rooms(1), new Rooms(), [], new BoxTree(Levels), default);
    }

    // Nearer to each other again only when there is a lot of room, so that it does not go back and forth.
    private int Next()
    {
        var excess = Excess;
        if (excess > 1)
        {
            return Further(_spacing, excess);
        }

        return _spacing > 0 && excess * MathF.Pow(Spacing / Spacings[_spacing - 1], 2) < 0.6f ? _spacing - 1 : _spacing;
    }

    private IReadOnlyList<TreeBox> Follow(IEnumerable<SceneObject> shown, Func<string, SolidLook> lookOf, bool isRecoloured)
    {
        _clock++;
        var changed = new List<TreeBox>();
        var (added, moved) = (new List<SolidThing>(), new List<SolidThing>());
        // Mostly one material has another colour, and nothing else about the forms changes.
        var (recolored, outdated) = (new HashSet<Known>(), new HashSet<Known>());
        foreach (var known in isRecoloured ? _forms.Values.Where(known => !known.Form.LooksAsBefore(lookOf)) : [])
        {
            if (known.Form.Recolor(lookOf))
            {
                Write(known.First, known.Form.Numbers);
                recolored.Add(known);
                continue;
            }

            known.Version = -1;
            outdated.Add(known);
        }

        foreach (var item in shown)
        {
            if (!IsSolid(item))
            {
                continue;
            }

            var isKnown = _things.TryGetValue(item, out var thing);
            if (isKnown && thing!.Version == item.Version && !outdated.Contains(thing.Known!))
            {
                thing.SeenAt = _clock;
                if (recolored.Contains(thing.Known!))
                {
                    changed.Add(thing.Around);
                }

                continue;
            }

            var form = FormOf(item, lookOf);
            if (form.Form.Root.Kind == 0)
            {
                Release(form);
                continue; // Only glass.
            }

            var pose = item.Shape == null ? Pose.Identity : item.Pose;
            if (thing == null)
            {
                _things.Add(item, thing = new SolidThing(item) { IsNew = true, Old = _before.TryGetValue(item, out var lit) ? lit : null });
                added.Add(thing);
            }
            else
            {
                changed.Add(thing.Around);
                moved.Add(thing);
                Release(thing.Known!);
            }

            // Its places stay the same as long as there are as many, and then its light goes with it.
            if (thing.Places != form.Form.Places)
            {
                thing.Old = thing.Lit;
                _places.Give(thing.FirstPlace, thing.Places);
                (thing.FirstPlace, thing.Places, thing.IsNew) = (_places.Take(form.Form.Places), form.Form.Places, true);
            }

            (thing.Known, thing.Form, thing.Version, thing.SeenAt, thing.Pose) = (form, form.Form, item.Version, _clock, pose);
            thing.Place();
            changed.Add(thing.Around);
        }

        var gone = _things.Values.Where(thing => thing.SeenAt != _clock).ToList();
        if (changed.Count + gone.Count == 0)
        {
            return [];
        }

        Version++;
        var isAnew = added.Count + moved.Count + gone.Count > _things.Count * Much || _nodes.Length == 0;
        foreach (var thing in gone)
        {
            changed.Add(thing.Around);
            _things.Remove(thing.Item);
            _places.Give(thing.FirstPlace, thing.Places);
            _rooms.Give(thing.At, 4);
            Release(thing.Known!);
            if (!isAnew)
            {
                _tree.Remove(thing.Leaf);
                _byLeaf[thing.Leaf] = null;
            }
        }

        foreach (var thing in added)
        {
            thing.At = _rooms.Take(4);
        }

        foreach (var thing in added.Concat(moved))
        {
            Write(thing.At, thing.Numbers());
        }

        if (!isAnew)
        {
            foreach (var thing in moved)
            {
                _tree.Move(thing.Leaf, thing.Around);
            }

            foreach (var thing in added)
            {
                Remember(_tree.Add(thing.Around), thing);
            }

            isAnew = _tree.IsTooDeep;
        }

        if (isAnew)
        {
            BuildAll();
        }

        WriteNodes(isAnew);
        return changed;
    }

    private void BuildAll()
    {
        var things = _things.Values.ToList();
        _tree.Build([.. things.Select(thing => thing.Around)]);
        _byLeaf.Clear();
        for (var i = 0; i < things.Count; i++)
        {
            Remember(i, things[i]);
        }
    }

    private void Remember(int leaf, SolidThing thing)
    {
        while (_byLeaf.Count <= leaf)
        {
            _byLeaf.Add(null);
        }

        (thing.Leaf, _byLeaf[leaf]) = (leaf, thing);
    }

    // The boxes over all things have a room of their own, with a few free places so that a new block does not move all of them.
    private void WriteNodes(bool isAnew)
    {
        var needed = _tree.Places * 4;
        if (isAnew || needed > _nodes.Length)
        {
            _rooms.Give(_nodes.At, _nodes.Length);
            var length = needed + Math.Max(needed / 8, 64);
            _nodes = (_rooms.Take(length), length);
            _tree.Changed.UnionWith(Enumerable.Range(0, _tree.Places));
        }

        foreach (var node in _tree.Changed)
        {
            var (left, right) = _tree.Below(node);
            // What was given back leads to itself or nowhere. Nothing leads to it.
            if (IsThere(left) && IsThere(right))
            {
                Write(_nodes.At + (node * 4), SolidForm.NodeOf(_tree, left, right, PlaceOf));
            }
        }

        _tree.Changed.Clear();
        var (at, kind) = _tree.Root == BoxTree.NoParent ? (0, 0) : PlaceOf(_tree.Root);
        Write(0, [new Vector4(at, kind, 0, 0)]);

        bool IsThere(int node)
        {
            return node >= 0 || (~node < _byLeaf.Count && _byLeaf[~node] != null);
        }

        (int, int) PlaceOf(int node)
        {
            return node < 0 ? (_byLeaf[~node]!.At, SolidForm.Copy) : (_nodes.At + (node * 4), SolidForm.Inner);
        }
    }

    private Known FormOf(SceneObject item, Func<string, SolidLook> lookOf)
    {
        var (key, version) = KeyOf(item);
        if (!_forms.TryGetValue(key, out var known) || known.Version != version)
        {
            var form = _ready.Remove(key, out var ready) && ready.Version == version && _readySpacing == _spacing ? ready.Form.Finish() : SolidForm.Of(item, lookOf, Spacing).Finish();
            if (known != null && known.Form.Numbers.Length == form.Numbers.Length)
            {
                // With other colours, or where it was before, it stays in its room.
                (known.Form, known.Version) = (form, version);
                Write(known.First, form.Numbers);
                known.Users++;
                return known;
            }

            known = _forms[key] = new Known(key, form, _rooms.Take(form.Numbers.Length)) { Version = version };
            Write(known.First, form.Numbers);
        }

        known.Users++;
        return known;
    }

    private void Release(Known known)
    {
        if (--known.Users > 0)
        {
            return;
        }

        _rooms.Give(known.First, known.Form.Numbers.Length);
        if (_forms.GetValueOrDefault(known.Key) == known)
        {
            _forms.Remove(known.Key);
        }
    }

    private void Write(int at, ReadOnlySpan<Vector4> numbers)
    {
        if (at + numbers.Length > _numbers.Length)
        {
            var rows = (at + numbers.Length + Wide - 1) / Wide;
            Array.Resize(ref _numbers, (rows + (rows / 4) + 1) * Wide);
        }

        numbers.CopyTo(_numbers.AsSpan(at));
        for (var row = at / Wide; row <= (at + numbers.Length - 1) / Wide; row++)
        {
            _rows.Add(row);
        }
    }

    private void Upload()
    {
        var high = _numbers.Length / Wide;
        if (_high != high)
        {
            _high = high;
            _texture?.Dispose();
            using var textures = factory.CreateTextureFactory();
            _texture = textures.CreateTexture(Wide, high, Format.R32G32B32A32Float, false);
            _texture.SetData(_numbers);
            Copied += high;
            _rows.Clear();
            return;
        }

        var (from, to) = (-1, -1);
        foreach (var row in _rows)
        {
            if (row != to)
            {
                Copy();
                from = row;
            }

            to = row + 1;
        }

        Copy();
        _rows.Clear();

        void Copy()
        {
            if (from >= 0)
            {
                _texture!.SetRows(_numbers, from, to - from);
                Copied += to - from;
            }
        }
    }

    public void Dispose()
    {
        _texture?.Dispose();
    }

    /// <summary>A form and where it is.</summary>
    internal sealed class Known(object key, SolidForm form, int first)
    {
        public object Key => key;

        public SolidForm Form
        {
            get;
            set;
        } = form;

        public int First => first;

        public int Version
        {
            get;
            set;
        }

        public int Users
        {
            get;
            set;
        }
    }
}

/// <summary>Something in the level that a ray can meet.</summary>
internal sealed class SolidThing(SceneObject item)
{
    public SceneObject Item => item;

    /// <summary>Around it in the level.</summary>
    public TreeBox Around
    {
        get;
        private set;
    }

    /// <summary>The first of its places that know their light, among those of all things, and how many it has.</summary>
    public int FirstPlace
    {
        get;
        set;
    }

    public int Places
    {
        get;
        set;
    }

    /// <summary>Whether nothing is known yet about the light at them. Whoever finds it out sets it back.</summary>
    public bool IsNew
    {
        get;
        set;
    }

    /// <summary>The form that its places belong to.</summary>
    public SolidForm Form
    {
        get;
        set;
    } = null!;

    /// <summary>When it is new: what it was before and where its light began then, or null when it was not there.</summary>
    public (SolidForm Form, int First)? Old
    {
        get;
        set;
    }

    /// <summary>Where the light is that is known of it.</summary>
    internal (SolidForm Form, int First)? Lit => IsNew ? Old : (Form, FirstPlace);

    /// <summary>Where the numbers are that say where it is.</summary>
    public int At
    {
        get;
        set;
    }

    internal SolidTree.Known? Known
    {
        get;
        set;
    }

    internal Pose Pose
    {
        get;
        set;
    }

    internal int Version
    {
        get;
        set;
    }

    internal int SeenAt
    {
        get;
        set;
    }

    internal int Leaf
    {
        get;
        set;
    }

    internal void Place()
    {
        var (around, center) = (Known!.Form.Around, Vector3.Zero);
        var (x, y, z) = Axes();
        var half = (around.Max - around.Min) * 0.5f;
        center = Pose.ToWorld((around.Max + around.Min) * 0.5f).ToVector3();
        // The axes are the rows of the way into it, so along each axis of the level a part of all three of its sides counts.
        var reach = new Vector3(Reach(0), Reach(1), Reach(2)) + new Vector3(1e-4f);
        Around = new TreeBox(center - reach, center + reach);

        float Reach(int axis)
        {
            return (Math.Abs(x[axis]) * half.X) + (Math.Abs(y[axis]) * half.Y) + (Math.Abs(z[axis]) * half.Z);
        }
    }

    // How to get from the level into its form, where that begins and what is at the top of it, and its first place.
    internal Vector4[] Numbers()
    {
        var ((x, y, z), at) = (Axes(), Pose.Position);
        var form = Known!.Form;
        return
        [
            new Vector4(x, -Vector3.Dot(x, at)), new Vector4(y, -Vector3.Dot(y, at)), new Vector4(z, -Vector3.Dot(z, at)),
            new Vector4(form.Root.At, form.Root.Kind, Known.First, FirstPlace)
        ];
    }

    private (Vector3 X, Vector3 Y, Vector3 Z) Axes()
    {
        return (Pose.DirectionToWorld(Vector3.UnitX).ToVector3(), Pose.DirectionToWorld(Vector3.UnitY).ToVector3(), Pose.DirectionToWorld(Vector3.UnitZ).ToVector3());
    }
}
