//
// FaceLight.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>For tests: a graphics card that is worse than the one in this computer, or light that is not finished.</summary>
/// <param name="DropsEvery">Every so many turns it drops everything that it was given, without a word. 0 when it does what it is told.</param>
/// <param name="Slower">So many times it does the work of each ray.</param>
/// <param name="Rounds">After so many rounds no more light is found, as if one looked at it then. 0 for as many as it takes.</param>
internal readonly record struct CardTrial(int DropsEvery = 0, int Slower = 0, int Rounds = 0);

/// <summary>The light that comes to every place on the faces of a level from all around: from the sky, and from the sun and lamps by way of other faces.</summary>
/// <remarks>
///     Each place sends rays into all directions, and asks the faces that they meet how much light those get, from sun and lamps and from their own places. So
///     with every round the light has gone from wall to wall once more. It is found a few places at a time, in many frames, nearest first.
///     <para>
///         There are two pictures with a pixel for each place: what was found last, and what is shown. The second follows the first within a moment, so nothing
///         jumps. A pixel of what is shown is the light times how much of it is there already, and that in its alpha, so the first that comes counts at once.
///     </para>
/// </remarks>
internal sealed class FaceLight : IDisposable
{
    // Rays from every place in one round. A card works on many places at the same time, but on the rays of one place one after the other, so they are few.
    private const int Rays = 16;

    // Light on a plain wall has no blotches only after many rays. A small level gets all of them, a large one as many as it can have within some seconds.
    private const int FewestRounds = 20, MostRounds = 64, RaysInAll = 12_000_000;

    // How many rays all places together send in one go at first, and how many at least and at most. A card that was given too much at once drops it without
    // a word, so this begins small.
    private const double FirstRays = 1024, FewestRays = 4096, MostRays = 60_000;

    // How long a whole frame should take, and how long the rays in it may take in any case, in milliseconds. While the camera or something in the level moves, and so long after
    // it in seconds, everything has to stay quick, and when there is no time left the light waits. A hand on the pointer or the keys leaves it more, because the picture stays as it is. Every so many frames has no rays, to see what the rest takes.
    private const double Aim = 24, Least = 7, AimMoving = 6, AimUsed = 11, LeastMoving = 1.5, Rest = 0.2;
    private const int Pause = 16;

    // How many of them the card may have at the same time.
    private const int MostSent = 3, MostWaited = 8;

    // A place that has asked in few directions is wrong by itself, and a plain wall has spots then. So a new level shows each place mixed with those around it: by so many places, squared, after
    // one round, by less the more is known, and not at all any more after so many rounds. One step of it goes so far at most.
    private const double Width = 6, Alone = 12, OneStep = 0.36;

    // How long it takes until what is shown is nearly what was found, and until the first light of a level is there, in seconds.
    private const double Follows = 0.1, Comes = 0.4;

    private const int Wide = SolidTree.Wide, PartHigh = 16, AtOnce = Wide * PartHigh, MostSpans = 120;

    private readonly IGraphicsFactory _factory;
    private readonly CardTrial _trial;
    private readonly IConstantBuffer _constants;
    private readonly IConstantBuffer _frame;
    private readonly List<IDisposable> _owned = [];
    private readonly ITexture _part;
    private readonly ISampler _sampler;
    private readonly IPipeline _gather, _keep, _follow, _copy, _forget, _sign, _fetch, _lay, _link, _smooth;
    private readonly Queue<Portion> _sent = [];
    private readonly Stack<(ITexture Picture, IReadback Back)> _signs = [];
    private (ITexture Shown, ITexture Found)? _pictures;
    private int _high;
    private (int, object) _of;
    private List<SolidThing> _order = [];
    private int _round, _thing, _place;
    private long _last, _arrived;
    private double _rate, _rest = -1;
    private int _most = (int)FirstRays;
    private long _moved, _used;
    private Vector3 _eye;
    private double _fewest = FewestRays;
    private bool _isKnown;
    private int _rounds;
    private bool _isFirst = true;
    private int _since, _waited, _turns, _dark;
    private ITexture? _old;
    private int _oldHigh;
    private int _number;
    private bool _isPrepared;
    private (ITexture Links, ITexture One, ITexture Other)? _soft;
    private TextureView? _softened;
    private int _linked = -1, _known;
    private double _left;

    public FaceLight(IGraphicsFactory factory, CardTrial trial = default)
    {
        (_factory, _trial) = (factory, trial);
        _constants = Own(factory.CreateConstantBuffer(new FaceConstants()));
        _frame = Own(factory.CreateConstantBuffer(new FrameConstants()));
        using var textures = factory.CreateTextureFactory();
        _sampler = Own(factory.CreateSampler(TextureAddressMode.Clamp, TextureAddressMode.Clamp, Filter.Nearest, ComparisonFunction.Never));
        _part = Own(textures.CreateRenderTarget(Wide, PartHigh, Format.R16G16B16A16Float));
        var replace = Own(factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add));
        var over = Own(factory.CreateBlendState(true, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add));
        var depth = Own(factory.CreateDepthStencilState(false, false, ComparisonFunction.Always));
        var raster = Own(factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false));
        var spans = Own(factory.CreateShader(ShaderStage.Vertex, FaceLightShaders.SpanVertex, VertexType.Unknown, []));
        var screen = Own(factory.CreateShader(ShaderStage.Vertex, LookShaders.ScreenVertex, VertexType.Unknown, []));
        _gather = Pipeline(spans, FaceLightShaders.Gather(_trial.Slower), replace);
        _keep = Pipeline(spans, FaceLightShaders.Keep, replace);
        _forget = Pipeline(spans, FaceLightShaders.Nothing, replace);
        _fetch = Pipeline(spans, FaceLightShaders.Fetch, replace);
        _lay = Pipeline(spans, FaceLightShaders.Lay, replace);
        _follow = Pipeline(screen, FaceLightShaders.Follow, over);
        _copy = Pipeline(screen, FaceLightShaders.Copy, replace);
        _sign = Pipeline(screen, FaceLightShaders.Sign, replace);
        _link = Pipeline(spans, FaceLightShaders.Links, replace);
        _smooth = Pipeline(screen, FaceLightShaders.Smooth, replace);
        for (var i = 0; i < MostSent; i++)
        {
            _signs.Push((Own(textures.CreateRenderTarget(1, 1, Format.R8G8B8A8UNorm)), Own(factory.CreateReadback())));
        }

        IPipeline Pipeline(Shader vertex, string pixel, IBlendState blend)
        {
            return Own(factory.CreatePipeline(vertex, Own(factory.CreateShader(ShaderStage.Pixel, pixel, VertexType.Unknown, [])), vertex.InputLayout, blend, depth, raster, new Viewport(0, 0, 1, 1),
                PrimitiveTopology.TriangleList));
        }
    }

    /// <summary>What is shown, or null when nothing has a place.</summary>
    public TextureView? View => _pictures?.Shown.View;

    /// <summary>How much of it counts: 0 until every place of a new level has some light, and soon after that 1.</summary>
    public float Strength
    {
        get;
        private set;
    }

    /// <summary>Whether there is more to find, or what is shown is not yet what was found.</summary>
    public bool IsWorking
    {
        get;
        private set;
    }

    /// <summary>The light as it was found last, and in its alpha 1 and how much of what a place sees is the inside of something. For tests.</summary>
    public TextureView? Found => _pictures?.Found.View;

    // With how much weight, in rounds, the light from before is averaged with that of this round. In a new level there is none at first. When something has changed, the light from before
    // still counts, so that it goes over into the new one without a flicker.
    private int Before => _isFirst ? _round * 3 / 4 : Math.Max(3, _round - 4);

    /// <summary>What both pictures need on the graphics card, in bytes.</summary>
    public long Bytes => (long)_high * Wide * (_soft == null ? 16 : 40);

    /// <summary>How many parts of the work the card has dropped, so that they were done again. For measuring and tests.</summary>
    public int Lost
    {
        get;
        private set;
    }

    /// <summary>Somebody moves the pointer, types or presses something. For a moment there are no more rays than there is time for.</summary>
    public void Attend()
    {
        _used = Stopwatch.GetTimestamp();
    }

    /// <summary>Does a part of the work.</summary>
    /// <param name="commands">For recordings of its own.</param>
    /// <param name="tree">The solids.</param>
    /// <param name="changed">Where they have changed.</param>
    /// <param name="light">Sun, lamps and sky.</param>
    /// <param name="lighting">Another object when those are others.</param>
    /// <param name="eye">What is near it comes first.</param>
    /// <param name="waits">Whether to wait for the card, for pictures that are made in one go.</param>
    public void Work(ICommandList commands, SolidTree tree, IReadOnlyList<TreeBox> changed, LightInView light, object lighting, Vector3 eye, bool waits)
    {
        if (tree.Things.Count == 0 || tree.View == null)
        {
            (IsWorking, Strength) = (false, 0);
            return;
        }

        if (_eye != eye || _of != (tree.Version, lighting))
        {
            // A new level is no movement.
            (_eye, _moved) = (eye, Strength > 0 ? Stopwatch.GetTimestamp() : _moved);
        }

        Arrive(waits);
        commands.Clear();
        var isFirst = _pictures == null;
        var fresh = tree.Things.Where(thing => thing.IsNew).ToList();
        // What is in the level already, but has other places now.
        var known = isFirst ? [] : fresh.Where(thing => thing.Old != null).ToList();
        var source = _pictures;
        var isPrepared = Fit(commands, tree.Places, known.Sum(thing => thing.Places) > AtOnce);
        if (fresh.Count > 0 && !isFirst)
        {
            isPrepared = true;
            var old = known.Count > 0 ? Remembered(known) : null;
            Carry(commands, source!.Value.Found.View, _pictures!.Value.Found.View, fresh, known, old, light);
            Carry(commands, source.Value.Shown.View, _pictures.Value.Shown.View, fresh, known, old, light);
            if (_soft != null)
            {
                Spans(commands, _forget, _soft.Value.Links.View, _high, fresh.SelectMany(thing => Cut(thing.FirstPlace, thing.Places, thing.At, 0, 0)), light, null);
            }
        }

        if (source is { } gone && gone != _pictures)
        {
            commands.Begin("Map: back to the window", null);
            commands.SetRenderTarget(null, null);
            commands.End();
            commands.Submit();
            commands.Clear();
            gone.Shown.Dispose();
            gone.Found.Dispose();
        }

        var dark = isFirst ? [] : fresh.Where(thing => thing.Old == null).ToHashSet();
        foreach (var thing in fresh)
        {
            (thing.IsNew, thing.Old) = (false, null);
        }

        if (_of != (tree.Version, lighting))
        {
            _of = (tree.Version, lighting);
            foreach (var portion in _sent)
            {
                portion.IsOld = true;
            }

            _turns += _round + 1;
            _known = Strength <= 0 ? 0 : _known + _round;
            (_isFirst, _round, _thing, _place) = (Strength <= 0, 0, 0, 0);
            _rounds = Math.Clamp(RaysInAll / Rays / Math.Max(tree.Things.Sum(thing => thing.Places), 1), FewestRounds, MostRounds);
            _rounds = _trial.Rounds > 0 ? _trial.Rounds : _rounds;
            // What has only just come and has no light yet is the first, and does not wait until there is time.
            _order = [.. tree.Things.OrderBy(thing => dark.Contains(thing) ? 0 : 1).ThenBy(thing => Priority(thing.Around))];
            _dark = dark.Count;
            IsWorking = true;
            _left = Follows * 6;
        }

        Portion? sent = null;
        if (IsWorking)
        {
            // Without room for a part of the work, what was prepared is noticed with the next one.
            _isPrepared |= isPrepared;
            sent = Gather(commands, light, tree.View);
            var now = Stopwatch.GetTimestamp();
            var passed = _last == 0 ? 0 : Math.Min(Stopwatch.GetElapsedTime(_last, now).TotalSeconds, 0.05);
            // Even the least of it is enough for a place that had no light.
            passed = Math.Max(passed, 0.002);
            _last = now;
            var isDone = _round == _rounds && _sent.Count == 0 && sent == null;
            Strength = _round == 0 && _isFirst ? 0 : (float)Math.Min(Strength + passed / Comes, 1);
            _left -= isDone ? passed : 0;
            IsWorking = !isDone || _left > 0 || Strength < 1;
            // The last step goes all the way.
            var found = Soften(commands, tree, light, sent != null || isPrepared) ?? _pictures!.Value.Found.View;
            Screen(commands, _follow, _pictures!.Value.Shown.View, found, IsWorking ? (float)(1 - Math.Exp(-passed / Follows)) : 1);
        }

        if (!IsWorking)
        {
            (_last, _arrived) = (0, 0);
        }

        if (_trial.DropsEvery > 0 && sent != null && _number % _trial.DropsEvery == 0)
        {
            commands.Clear();
        }

        commands.Begin("Map: back to the window", null);
        commands.SetRenderTarget(null, null);
        commands.End();
        commands.Submit();
        if (sent != null)
        {
            sent.Back.Ask(sent.Picture.View);
            _sent.Enqueue(sent);
        }

        // First where something has changed, then what is near.
        float Priority(TreeBox box)
        {
            var near = Away(box, new TreeBox(eye, eye));
            foreach (var place in changed.Count is > 0 and < 32 ? changed : [])
            {
                near = Math.Min(near, Away(box, place) * 0.01f);
            }

            return near;
        }

        static float Away(TreeBox a, TreeBox b)
        {
            return Vector3.Max(Vector3.Max(a.Min - b.Max, b.Min - a.Max), Vector3.Zero).LengthSquared();
        }
    }

    // Looks which parts of the work are done, and how long they took. What was dropped is done again, and less of it at once.
    private void Arrive(bool waits)
    {
        // Frames that follow each other are done after a few of them. When this one goes on and on, as for a picture that is drawn in a loop, nobody has given the card anything yet.
        waits |= _sent.Count > 0 && ++_waited > MostWaited;
        while (_sent.TryPeek(out var portion) && portion.Back.Take(waits) is { } pixels)
        {
            _waited = 0;
            _sent.Dequeue();
            _signs.Push((portion.Picture, portion.Back));
            var now = Stopwatch.GetTimestamp();
            // Where the card does not say how long it has worked, the time between two frames has to do.
            var took = portion.Back.Milliseconds > 0 ? portion.Back.Milliseconds : _arrived == 0 ? 0 : Stopwatch.GetElapsedTime(_arrived, now).TotalMilliseconds;
            _arrived = now;
            if (pixels[0] != portion.Number)
            {
                Lost++;
                _most = Math.Max(Math.Min(_most, portion.Rays / 4), Rays);
                _fewest = Math.Min(_fewest, _most);
                if (portion.IsPrepared)
                {
                    // Nobody knows what is in the pictures now.
                    Drop();
                    (_of, Strength) = (default, 0);
                    return;
                }

                if (!portion.IsOld)
                {
                    (_round, _thing, _place) = portion.From;
                    foreach (var later in _sent)
                    {
                        later.IsOld = true;
                    }
                }

                continue;
            }

            // What went well can be more the next time, also when it was too little to say how long it took.
            if (portion.IsWhole && portion.Rays > 0)
            {
                _most = Math.Max(_most, (int)Math.Min(portion.Rays * 2, MostRays));
                _fewest = Math.Min(FewestRays, _most);
            }

            if (took < 1)
            {
                continue;
            }

            if (portion.Rays == 0)
            {
                // The first frame after a while is a slow one.
                _rest = _rest < 0 ? took : Math.Min(took, _rest * 1.2);
                continue;
            }

            // How many it does in a millisecond, a little of what it was before. Only a whole part says something about that.
            if (portion.IsWhole)
            {
                var rate = portion.Rays / Math.Max(took - _rest, 0.5);
                _rate = _rate <= 0 ? rate : Math.Clamp((_rate + rate) / 2, _rate / 2, _rate * 2);
            }
        }
    }

    private Portion? Gather(ICommandList commands, LightInView light, TextureView solids)
    {
        if (_round == _rounds || _signs.Count == 0)
        {
            return null;
        }

        var begin = (_round, _thing, _place);
        var isDark = _round == 0 && _thing < _dark;
        if (_rest < 0 || (++_since > (_isKnown ? Pause : 2) && !isDark))
        {
            // Until the first of them is back nothing is known about the card.
            _isKnown = _rest >= 0;
            _since = 0;
            return _sent.Count > 0 && _rest < 0 ? null : Signed(0, true, 0);
        }

        var isShown = Stopwatch.GetElapsedTime(_moved).TotalSeconds < Rest;
        var isMoving = isShown || Stopwatch.GetElapsedTime(_used).TotalSeconds < Rest;
        var time = isMoving ? (isShown ? AimMoving : AimUsed) - _rest : Math.Max(Aim - _rest, Least);
        if (isMoving && time < LeastMoving && !isDark)
        {
            return null;
        }

        // Never more than twice as many as have gone well before.
        var (room, used) = (Math.Clamp((int)(Math.Min(Math.Max(_rate * time, isMoving && !isDark ? Rays : _fewest), _most) / Rays), 1, Wide * PartHigh), 0);
        var (into, from) = (new List<Span>(), new List<Span>());
        while (used < room && _thing < _order.Count)
        {
            var thing = _order[_thing];
            var count = Math.Min(thing.Places - _place, room - used);
            into.AddRange(Cut(used, count, thing.At, _place, 0));
            from.AddRange(Cut(thing.FirstPlace + _place, count, thing.At, _place, used));
            used += count;
            _place += count;
            if (_place == thing.Places)
            {
                (_thing, _place) = (_thing + 1, 0);
            }
        }

        commands.Begin("Map: clear a part of the light", null);
        commands.SetRenderTarget(_part.View, null);
        commands.ClearRenderTarget(_part.View, new Color4(0, 0, 0, 0));
        commands.End();
        Spans(commands, _gather, _part.View, PartHigh, into, light, solids);
        Spans(commands, _keep, _pictures!.Value.Found.View, _high, from, light, null, _part.View);
        if (_thing == _order.Count)
        {
            (_round, _thing) = (_round + 1, 0);
        }

        return Signed(used * Rays, used == room, used - 1);

        // Last of all a number, but only when the last place has its light.
        Portion Signed(int sent, bool isWhole, int last)
        {
            _number = _number % 255 + 1;
            var (picture, back) = _signs.Pop();
            Screen(commands, _sign, picture.View, _part.View, _number / 255f, sent == 0 ? -1 : last);
            var isPrepared = _isPrepared;
            _isPrepared = false;
            return new Portion(picture, back, _number, begin, sent, isWhole, isPrepared);
        }
    }

    // What was found, with every place mixed with those around it, or null when each knows enough by itself.
    private TextureView? Soften(ICommandList commands, SolidTree tree, LightInView light, bool isOther)
    {
        var known = _known + _round + ((double)_thing / Math.Max(_order.Count, 1));
        if (known >= Alone)
        {
            Harden();
            return null;
        }

        // Which cells are whole is known after the first round. When something has changed the ways from before do until then.
        if (_round == 0 && _linked < 0)
        {
            return null;
        }

        if (_soft == null)
        {
            using var textures = _factory.CreateTextureFactory();
            _soft = (Made(), Made(), Made());

            ITexture Made()
            {
                return textures.CreateRenderTarget(Wide, _high, Format.R16G16B16A16Float);
            }
        }

        var (links, one, other) = _soft.Value;
        if (_round > 0 && _linked != _of.Item1)
        {
            _linked = _of.Item1;
            commands.Begin("Map: clear the ways between places", null);
            commands.SetRenderTarget(links.View, null);
            commands.ClearRenderTarget(links.View, new Color4(0, 0, 0, 0));
            commands.End();
            Spans(commands, _link, links.View, _high, tree.Things.SelectMany(thing => Cut(thing.FirstPlace, thing.Places, thing.At, 0, 0)), light, tree.View);
        }
        else if (!isOther && _softened != null)
        {
            return _softened;
        }

        // Each time a place takes so much of its four neighbours, which is a step of twice that, squared.
        var far = Width / Math.Max(known, 1) * (1 - (known / Alone));
        var times = Math.Max((int)Math.Ceiling(far / OneStep), 1);
        var from = _pictures!.Value.Found.View;
        for (var i = 0; i < times; i++)
        {
            Screen(commands, _smooth, one.View, from, (float)(far / times / 2), 0, links.View);
            (one, other, from) = (other, one, one.View);
        }

        return _softened = from;
    }

    private void Harden()
    {
        _soft?.Links.Dispose();
        _soft?.One.Dispose();
        _soft?.Other.Dispose();
        (_soft, _softened, _linked) = (null, null, -1);
    }

    private void Drop()
    {
        Harden();
        _pictures?.Shown.Dispose();
        _pictures?.Found.Dispose();
        _pictures = null;
    }

    // For each place of these things, one after the other, the number of the place where its light was before.
    private TextureView Remembered(List<SolidThing> things)
    {
        var known = new Dictionary<(SolidForm, SolidForm), int[]>();
        var numbers = new List<float>();
        foreach (var thing in things)
        {
            var (form, first) = thing.Old!.Value;
            if (!known.TryGetValue((form, thing.Form), out var places))
            {
                known.Add((form, thing.Form), places = OldPlaces.Of(form, thing.Form));
            }

            numbers.AddRange(places.Select(place => place < 0 ? -1f : first + place));
        }

        var rows = (numbers.Count + (Wide * 4) - 1) / (Wide * 4);
        if (_oldHigh < rows)
        {
            _old?.Dispose();
            using var textures = _factory.CreateTextureFactory();
            (_old, _oldHigh) = (textures.CreateTexture(Wide, rows, Format.R32G32B32A32Float, false), rows);
        }

        var data = new Vector4[Wide * _oldHigh];
        CollectionsMarshal.AsSpan(numbers).CopyTo(MemoryMarshal.Cast<Vector4, float>(data));
        _old!.SetData(data);
        return _old.View;
    }

    // Light goes with things to their new places. By way of the part, because somebody else may have had those before, and the picture can be the same one.
    private void Carry(ICommandList commands, TextureView from, TextureView into, List<SolidThing> fresh, List<SolidThing> known, TextureView? old, LightInView light)
    {
        var all = known.Sum(thing => thing.Places);
        for (var begin = 0; begin == 0 || begin < all; begin += AtOnce)
        {
            var (fetched, laid, first) = (new List<Span>(), new List<Span>(), 0);
            foreach (var thing in known)
            {
                var (low, high) = (Math.Max(first, begin), Math.Min(first + thing.Places, begin + AtOnce));
                if (low < high)
                {
                    fetched.AddRange(Cut(low - begin, high - low, thing.At, 0, low));
                    laid.AddRange(Cut(thing.FirstPlace + low - first, high - low, thing.At, 0, low - begin));
                }

                first += thing.Places;
            }

            Spans(commands, _fetch, _part.View, PartHigh, fetched, light, null, from, old);
            if (begin == 0)
            {
                Spans(commands, _forget, into, _high, fresh.SelectMany(thing => Cut(thing.FirstPlace, thing.Places, thing.At, 0, 0)), light, null);
            }

            Spans(commands, _lay, into, _high, laid, light, null, _part.View);
        }
    }

    // Both pictures are as high as all places need, and a little higher, so that they do not grow with every block.
    private bool Fit(ICommandList commands, int places, bool isOther)
    {
        var needed = (places + Wide - 1) / Wide;
        if (_pictures != null && !isOther && _high >= needed && _high <= needed * 2 + 8)
        {
            return false;
        }

        Harden();
        var high = needed + needed / 4 + 1;
        using var textures = _factory.CreateTextureFactory();
        var made = (Shown: textures.CreateRenderTarget(Wide, high, Format.R16G16B16A16Float), Found: textures.CreateRenderTarget(Wide, high, Format.R16G16B16A16Float));
        foreach (var picture in (ITexture[])[made.Shown, made.Found])
        {
            commands.Begin("Map: clear the light", null);
            commands.SetRenderTarget(picture.View, null);
            commands.ClearRenderTarget(picture.View, new Color4(0, 0, 0, 0));
            commands.End();
        }

        if (_pictures is { } old)
        {
            Screen(commands, _copy, made.Shown.View, old.Shown.View, 1);
            Screen(commands, _copy, made.Found.View, old.Found.View, 1);
        }

        (_pictures, _high) = (made, high);
        return true;
    }

    private void Screen(ICommandList commands, IPipeline pipeline, TextureView into, TextureView from, float part, int place = 0, TextureView? links = null)
    {
        commands.Begin("Map: light on faces", pipeline);
        commands.SetRenderTarget(into, null);
        commands.SetViewport(new Viewport(0, 0, into.Width, into.Height));
        commands.SetConstantBuffer(_constants, 0);
        commands.UpdateConstantBuffer(_constants, new FaceConstants { Work = new Vector4(into.Width, into.Height, place, part) });
        commands.SetSampler(_sampler, LookShaders.FirstInput);
        commands.SetTexture(from, LookShaders.FirstInput);
        if (links != null)
        {
            commands.SetSampler(_sampler, SolidShaders.Solids);
            commands.SetTexture(links, SolidShaders.Solids);
        }

        commands.Draw(3);
        commands.End();
    }

    private void Spans(ICommandList commands, IPipeline pipeline, TextureView into, int high, IEnumerable<Span> spans, LightInView light, TextureView? solids, TextureView? from = null, TextureView? old = null)
    {
        foreach (var some in spans.Chunk(MostSpans))
        {
            var numbers = new FaceConstants { Work = new Vector4(Wide, high, Rays, solids == null ? 0 : Before), Round = new Vector4(_round, (_turns + _round) % 1024, 0, 0) };
            for (var i = 0; i < some.Length; i++)
            {
                numbers.Spans[i * 2] = new Vector4(some[i].From, some[i].Row, some[i].To, 0);
                numbers.Spans[i * 2 + 1] = new Vector4(some[i].Thing, some[i].Place, some[i].Part, 0);
            }

            commands.Begin("Map: light on some faces", pipeline);
            commands.SetRenderTarget(into, null);
            commands.SetViewport(new Viewport(0, 0, Wide, high));
            commands.SetConstantBuffer(_constants, 0);
            commands.UpdateConstantBuffer(_constants, in numbers);
            if (solids != null)
            {
                commands.SetConstantBuffer(_frame, 1);
                commands.UpdateConstantBuffer(_frame, new FrameConstants());
                light.Bind(commands, _sampler);
                commands.SetSampler(_sampler, SolidShaders.Solids);
                commands.SetSampler(_sampler, SolidShaders.FaceLight);
                commands.SetTexture(solids, SolidShaders.Solids);
                commands.SetTexture(_pictures!.Value.Found.View, SolidShaders.FaceLight);
                commands.SetSampler(_sampler, LookShaders.FirstInput);
                commands.SetTexture(_pictures!.Value.Found.View, LookShaders.FirstInput);
            }
            else if (from != null)
            {
                commands.SetSampler(_sampler, LookShaders.FirstInput);
                commands.SetTexture(from, LookShaders.FirstInput);
            }

            if (old != null)
            {
                commands.SetSampler(_sampler, SolidShaders.Solids);
                commands.SetTexture(old, SolidShaders.Solids);
            }

            commands.Draw(some.Length * 6);
            commands.End();
        }
    }

    // A range of pixels that go on from one row to the next, as pieces of rows.
    private static IEnumerable<Span> Cut(int first, int count, int thing, int place, int part)
    {
        for (var done = 0; done < count;)
        {
            var (row, from) = Math.DivRem(first + done, Wide);
            var length = Math.Min(Wide - from, count - done);
            yield return new Span(from, row, from + length, thing, place + done, part + done);
            done += length;
        }
    }

    public void Dispose()
    {
        Drop();
        _old?.Dispose();
        foreach (var item in Enumerable.Reverse(_owned))
        {
            item.Dispose();
        }
    }

    private T Own<T>(T made) where T : IDisposable
    {
        _owned.Add(made);
        return made;
    }

    // A part of the work that the card has: where it began, so that it can be done again. Old when it is about something that has changed since.
    private sealed record Portion(ITexture Picture, IReadback Back, int Number, (int Round, int Thing, int Place) From, int Rays, bool IsWhole, bool IsPrepared)
    {
        public bool IsOld
        {
            get;
            set;
        }
    }

    // Pixels in a row: which thing they belong to, the number of the first among its places, and where that is in the part that was found in one go.
    private readonly record struct Span(int From, int Row, int To, int Thing, int Place, int Part);

    [StructLayout(LayoutKind.Sequential)]
    private struct FaceConstants
    {
        public Vector4 Work;
        public Vector4 Round;
        public SpanNumbers Spans;
    }

    [InlineArray(MostSpans * 2)]
    private struct SpanNumbers
    {
        private Vector4 _first;
    }
}
