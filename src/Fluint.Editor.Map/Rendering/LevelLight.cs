//
// LevelLight.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The sun, its shadows and the lamps of the level on the graphics card.</summary>
/// <remarks>
///     Shadows are a picture of the level as the sun sees it, which says for each pixel how far the light came. There is one of the whole
///     level. It has nothing to do with the camera, so it stays as it is while somebody looks around, and is only drawn again when the level
///     or the sun has changed. In a large level its pixels are large. There every camera has a second, finer one of what is near it. That
///     one moves in large steps of whole pixels, so its edges do not crawl.
///     <para>
///         Every lamp has six pictures, one to every side, all next to each other in one large picture for all views. The four strongest of the level have
///         larger ones. Each is only drawn again when the level or the lamps have changed.
///     </para>
/// </remarks>
internal sealed class LevelLight : IDisposable
{
    /// <summary>In pixels.</summary>
    private const int Pixels = 2048;

    // Half the width of the finer picture in metres: at least and at most, and in parts of how far away is what the camera looks at.
    private const float NearLeast = 8, NearMost = 64, NearPart = 0.8f;

    // For so many milliseconds of a frame the forms of new solids are made.
    private const double Preparing = 8;

    // Where a lamp begins to see.
    private const float LampNear = 0.02f;

    // How bright white paper still is where the light of a lamp ends.
    private const float Darkest = 0.01f;

    // What glows and is around a lamp is its bulb, and lets its light out.
    private static readonly FacePass LampPass = new() { Name = "shadows of lamps", Which = LookFaces.Solid, Shader = "if (glow > 0.0) {\ndiscard;\n}\nout_color = vec4(depth, 0.0, 0.0, 1.0);" };

    private static readonly FacePass Pass = new() { Name = "shadows", Which = LookFaces.Solid, Shader = "out_color = vec4(depth, 0.0, 0.0, 1.0);" };

    // For all views that are not cut open.
    private readonly LightPictures _shared = new();
    private readonly IGraphicsFactory _factory;
    private readonly IConstantBuffer _frameConstants;
    private readonly LevelGeometry _geometry;
    private readonly IConstantBuffer _handConstants;
    private readonly IConstantBuffer _lightConstants;
    private readonly ILevelLights? _lights;
    private readonly LookPipelines _pipelines;
    private readonly IConstantBuffer _groundConstants;
    private readonly IConstantBuffer _thingConstants;
    private readonly ITexture _nothing;
    private LevelLighting _lighting = LevelLighting.Default;
    private IReadOnlyList<LevelLamp> _strongest = [];
    private readonly IPipeline _empty;
    private readonly SkyPictures _sky;
    private readonly List<IDisposable> _owned = [];
    private (LevelDocument? Document, int Version) _of;
    private MapScene? _scene;
    private Palette? _palette;
    private FaceLight? _faces;
    private int _turn;
    private (int Turn, string View) _worked;
    private bool _isBehind;

    public LevelLight(IGraphicsFactory factory, LevelGeometry geometry, LookPipelines pipelines, ILevelLights? lights)
    {
        (_factory, _geometry, _pipelines, _lights) = (factory, geometry, pipelines, lights);
        _frameConstants = factory.CreateConstantBuffer(new FrameConstants());
        _handConstants = factory.CreateConstantBuffer(new HandConstants());
        _groundConstants = factory.CreateConstantBuffer(new GroundConstants());
        _thingConstants = factory.CreateConstantBuffer(new ThingConstants());
        _lightConstants = factory.CreateConstantBuffer(new LightConstants());
        _sky = new SkyPictures(factory);
        using var textures = factory.CreateTextureFactory();
        _nothing = textures.CreateTexture(1, 1, Format.R8G8B8A8UNorm);
        _nothing.SetData(new byte[4]);
        var vertex = Own(factory.CreateShader(ShaderStage.Vertex, LookShaders.FarVertex, VertexType.Unknown, []));
        _empty = Own(factory.CreatePipeline(vertex, Own(factory.CreateShader(ShaderStage.Pixel, "layout(location = 0) out vec4 out_color;\n\nvoid main()\n{\nout_color = vec4(0.0);\n}\n", VertexType.Unknown, [])),
            vertex.InputLayout, Own(factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add)),
            Own(factory.CreateDepthStencilState(true, true, ComparisonFunction.Always)), Own(factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false)), new Viewport(0, 0, 1, 1), PrimitiveTopology.TriangleList));
    }

    /// <summary>What the level has. For tests.</summary>
    public LevelLighting Lighting => _lighting;

    /// <summary>How often a sky was calculated. For tests.</summary>
    public int Skies => _sky.Calculated;

    /// <summary>Whether the light that goes from wall to wall is still being found.</summary>
    public bool IsWorking => _isBehind || _faces?.IsWorking == true;

    /// <summary>For tests. It has to be set before anything is drawn.</summary>
    internal CardTrial Trial
    {
        get;
        set;
    }

    /// <summary>See <see cref="MapRenderer.Attend" />.</summary>
    public void Attend()
    {
        _faces?.Attend();
    }

    /// <summary>The solids and the light on their faces, as far as somebody has asked for them. For measuring and tests.</summary>
    public (SolidTree? Solids, FaceLight? Faces) FromWalls => (_scene == null || _palette == null || _faces == null ? null : _geometry.SolidsOf(_scene, _palette, TimeSpan.MaxValue).Tree, _faces);

    /// <summary>How many pictures of shadows were drawn. For measuring and tests.</summary>
    public int Drawn
    {
        get;
        private set;
    }

    /// <summary>Follows the lights of the level, once per frame.</summary>
    public void Update(MapScene scene, Palette palette)
    {
        (_scene, _palette) = (scene, palette);
        _turn++;
        if (_lights == null || scene.Document is not { } document)
        {
            return;
        }

        var of = (document, scene.Version);
        if (_of != of)
        {
            _lighting = _lights.Of(document);
            _strongest = [.. _lighting.Lamps.OrderByDescending(Brightness)];
            _of = of;
        }
    }

    /// <summary>Draws the shadows that a view needs, if they are not there yet.</summary>
    /// <param name="commands">For recordings of its own.</param>
    /// <param name="near">The finer picture of this view.</param>
    /// <param name="view">The view.</param>
    /// <param name="open">When the view is cut: what it takes to draw the level without what is cut away, so that a roof that is gone keeps no light out.</param>
    /// <param name="withFaces">Whether the view also shows the light that goes from wall to wall.</param>
    /// <returns>All that its shaders need.</returns>
    public LightInView DrawShadows(ICommandList commands, ShadowPicture near, MapView view, CutLight? open = null, bool withFaces = false)
    {
        var light = Shadows(commands, near, view, open);
        if (!withFaces || _scene == null || _palette == null || _geometry.SolidBounds == null)
        {
            return light;
        }

        // Once in a frame, or as often as one view is drawn in it. Then it is for a picture that is made in one go, and there is time.
        var (isFirst, waits) = (_worked.Turn != _turn, _worked == (_turn, view.Id));
        var (tree, changed, isReady) = !_isBehind || isFirst || waits ? _geometry.SolidsOf(_scene, _palette, waits ? TimeSpan.MaxValue : TimeSpan.FromMilliseconds(Preparing)) : (_geometry.Solids!, [], false);
        _isBehind = !isReady;
        if (tree.IsTooMuch || tree.View == null)
        {
            _worked = (_turn, view.Id);
            return light;
        }

        _faces ??= new FaceLight(_factory, Trial);
        if (changed.Count > 0 || isFirst || waits)
        {
            _worked = (_turn, view.Id);
            _faces.Work(commands, tree, changed, light, _lighting, view.IsFlat ? view.Camera.Target : view.Camera.Position, waits);
        }

        (light.Constants.Sky.Y, light.Constants.Sky.Z) = (_faces.Strength, open == null ? 0 : 1);
        return light with { Solids = tree.View, Faces = _faces.View, Found = _faces.Found };
    }

    private LightInView Shadows(ICommandList commands, ShadowPicture near, MapView view, CutLight? open)
    {
        var pictures = open?.Pictures ?? _shared;
        var sun = _lighting.Sun;
        var lamps = Lamps(view);
        var (above, shadows) = (_nothing.View, _nothing.View);
        var constants = new LightConstants { Shades = new Vector4(0, 0, 0, MathF.Tan(Math.Clamp(sun.Size, 0, 20) * MathF.PI / 360)) };
        if (_lighting.Sky is { } sky)
        {
            above = _sky.Of(commands, sun, sky);
            constants.Sky.X = 1;
            sun = sun with { Color = sun.Color * Atmosphere.SunThrough(sun.Towards.Y, sky.Haze) };
        }
        else
        {
            _sky.Forget();
            pictures.Sky.Dispose();
        }

        if (_lighting.Mist is { } mist)
        {
            (constants.Mist, constants.MistColor) = (new Vector4(mist.Thick, mist.Bottom, mist.Height, 0), new Vector4(mist.Color, 0));
        }

        (constants.Sun, constants.SunColor) = (new Vector4(sun.Towards, 0), new Vector4(sun.Color, lamps.Count));
        if (_geometry.SolidBounds is not { } bounds)
        {
            Fill();
            return With(_nothing.View, _nothing.View, _nothing.View);
        }

        if (_lighting.Sky != null)
        {
            shadows = DrawSkyShadows(commands, pictures.Sky, bounds, open, out constants.SkyForm);
        }

        DrawLamps(commands, pictures, lamps, bounds, open);
        constants.Shades.Z = pictures.Lamps.Places.Length == 0 ? 0 : LampPictures.HeightFor(pictures.Lamps.Places.Length);
        Fill();
        var shades = pictures.Lamps.Map?.TextureView ?? _nothing.View;
        if (sun.Color == Vector3.Zero)
        {
            return With(shades, _nothing.View, _nothing.View);
        }

        var forward = -sun.Towards;
        var right = Vector3.Normalize(Vector3.Cross(forward, Math.Abs(forward.Y) > 0.99f ? new Vector3(0, 0, -1) : Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        var (low, high) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
        foreach (var corner in bounds.Corners())
        {
            var at = new Vector3(Vector3.Dot(corner, right), Vector3.Dot(corner, up), Vector3.Dot(corner, forward));
            (low, high) = (Vector3.Min(low, at), Vector3.Max(high, at));
        }

        // Where the light is counted from: a little before the first block. Both pictures count from there.
        var axes = new Axes(right, up, forward, low.Z - 1, high.Z - low.Z + 2);

        // In steps, so that the pixels stay where they are when a block is moved at the edge of the level.
        var needed = Math.Max(high.X - low.X, high.Y - low.Y) * 0.5f + 0.1f;
        var step = MathF.Pow(2, MathF.Ceiling(MathF.Log2(needed)) - 3);
        var all = new ShadowForm(new Vector2(Snapped((low.X + high.X) * 0.5f, step), Snapped((low.Y + high.Y) * 0.5f, step)), MathF.Ceiling((needed + step * 0.5f) / step) * step);
        Draw(commands, pictures.All, axes, all, open);
        constants.Sun.W = 1;
        (constants.ShadowRight, constants.ShadowTop, constants.ShadowForward) = (new Vector4(right, 0), new Vector4(up, 0), new Vector4(forward, -axes.From));
        constants.AllShadows = new Vector4(all.Middle.X, all.Middle.Y, all.Half, Pixels);
        // Only sizes that are twice as large as the one before, so it is not drawn again with every step towards something.
        var away = Vector3.Distance(view.Camera.Position, view.Camera.Target);
        var half = MathF.Pow(2, MathF.Ceiling(MathF.Log2(Math.Clamp(away * NearPart, NearLeast, NearMost))));
        if (view.IsFlat || all.Half <= half * 1.25f)
        {
            near.Dispose();
            return With(shades, pictures.All.Map!.TextureView, _nothing.View);
        }

        var middle = view.Camera.Position + view.Forward * Math.Min(away, half * 0.6f);
        var nearStep = half / 8;
        var close = new ShadowForm(new Vector2(Snapped(Vector3.Dot(middle, right), nearStep), Snapped(Vector3.Dot(middle, up), nearStep)), half);
        Draw(commands, near, axes, close, open);
        constants.NearShadows = new Vector4(close.Middle.X, close.Middle.Y, close.Half, Pixels);
        return With(shades, pictures.All.Map!.TextureView, near.Map!.TextureView);

        LightInView With(TextureView ofLamps, TextureView ofAll, TextureView ofNear)
        {
            return new LightInView(_lightConstants, constants, ofLamps, ofAll, ofNear, above, shadows);
        }

        void Fill()
        {
            for (var i = 0; i < lamps.Count; i++)
            {
                constants.Lamps[i * 2] = new Vector4(lamps[i].Position, Array.IndexOf(pictures.Lamps.Places, lamps[i].Position) + 1);
                constants.Lamps[i * 2 + 1] = new Vector4(lamps[i].Color, ReachOf(lamps[i]));
            }
        }
    }

    public void Dispose()
    {
        _shared.Dispose();
        _faces?.Dispose();
        _nothing.Dispose();
        _sky.Dispose();
        foreach (var item in Enumerable.Reverse(_owned))
        {
            item.Dispose();
        }

        _frameConstants.Dispose();
        _handConstants.Dispose();
        _groundConstants.Dispose();
        _thingConstants.Dispose();
        _lightConstants.Dispose();
    }

    private T Own<T>(T made) where T : IDisposable
    {
        _owned.Add(made);
        return made;
    }

    private static float Snapped(float number, float step)
    {
        return MathF.Round(number / step) * step;
    }

    // Every pixel asks every lamp, so there is a limit: those that are brightest where the camera is.
    private IReadOnlyList<LevelLamp> Lamps(MapView view)
    {
        if (_strongest.Count <= LookShaders.MostLamps)
        {
            return _strongest;
        }

        var eye = view.IsFlat ? view.Camera.Target : view.Camera.Position;
        return [.. _strongest.OrderByDescending(lamp => Brightness(lamp) / (1 + Vector3.DistanceSquared(lamp.Position, eye))).Take(LookShaders.MostLamps)];
    }

    // It gets weaker with the square of the distance and never ends. Where nobody sees it any more it is made to end, so that what is far away need not ask.
    internal static float ReachOf(LevelLamp lamp)
    {
        return MathF.Sqrt(Math.Max(lamp.Color.X, Math.Max(lamp.Color.Y, lamp.Color.Z)) / Darkest);
    }

    private static float Brightness(LevelLamp lamp)
    {
        return lamp.Color.X + lamp.Color.Y + lamp.Color.Z;
    }

    /// <summary>Draws what the lamps of a view see, as far as it is not there yet.</summary>
    private void DrawLamps(ICommandList commands, LightPictures pictures, IReadOnlyList<LevelLamp> lamps, LevelBounds bounds, CutLight? open)
    {
        var all = pictures.Lamps;
        var slots = Math.Min(_strongest.Count, LampPictures.Most);
        var isNew = all.Of != (_geometry.Uploads, open?.Section) || all.Map == null || all.Places.Length != slots;
        if (isNew)
        {
            if (all.Places.Length != slots)
            {
                all.Dispose();
                all.Places = new Vector3?[slots];
                all.UsedAt = new long[slots];
            }

            all.Of = (_geometry.Uploads, open?.Section);
            Array.Clear(all.Places);
            if (slots == 0)
            {
                return;
            }

            all.Map ??= _factory.CreateSwapchain(new SwapChainDescriptor(LampPictures.Width, LampPictures.HeightFor(slots), true, false, SwapEffect.Discard, Format.R32Float));
        }

        var now = ++all.Clock;
        List<int>? missing = null;
        foreach (var lamp in lamps)
        {
            var slot = Array.IndexOf(all.Places, lamp.Position);
            if (slot < 0)
            {
                // The strongest of the level have the large pictures, whatever a view sees. Among the others the one goes that nobody has asked for the longest.
                slot = Enumerable.Range(0, Math.Min(slots, LampPictures.Large)).FirstOrDefault(i => _strongest[i].Position == lamp.Position, -1);
                if (slot < 0)
                {
                    slot = Enumerable.Range(LampPictures.Large, slots - LampPictures.Large).MinBy(i => all.Places[i] == null ? -1 : all.UsedAt[i]);
                }

                all.Places[slot] = lamp.Position;
                (missing ??= []).Add(slot);
            }

            all.UsedAt[slot] = now;
        }

        if (missing == null || all.Map is not { } map)
        {
            return;
        }

        Drawn++;
        var isFirst = isNew;
        foreach (var slot in missing)
        {
            var eye = all.Places[slot]!.Value;
            var range = LampNear * 2;
            foreach (var corner in bounds.Corners())
            {
                range = Math.Max(range, Vector3.Distance(corner, eye) + 1);
            }

            var (left, top, pixels) = LampPictures.PartOf(slot);
            var reach = LampPictures.HalfOf(pixels);
            if (!isNew)
            {
                Empty(commands, map, new Viewport(left, top, 6 * pixels, pixels));
            }

            for (var side = 0; side < 6; side++)
            {
                // The same axes as in lamplight() of LookShaders.
                var way = side % 2 == 0 ? 1 : -1;
                var forward = (side / 2) switch { 0 => new Vector3(way, 0, 0), 1 => new Vector3(0, way, 0), _ => new Vector3(0, 0, way) };
                var up = side / 2 == 1 ? Vector3.UnitZ : Vector3.UnitY;
                var half = LampNear * reach;
                Draw(commands, map, new Viewport(left + side * pixels, top, pixels, pixels), isFirst, LampPass, new ViewCut(eye, Vector3.Cross(forward, up), up, forward, reach), new Vector4(eye, 1),
                    Matrix.LookAtRH(eye, eye + forward, up), Matrix.PerspectiveOffCenterRH(-half, half, -half, half, LampNear, range), open);
                isFirst = false;
            }
        }

        map.Present();
    }

    // A graphics card can only clear all of a picture. So for one part of it a triangle is drawn that is infinitely far away.
    private void Empty(ICommandList commands, ISwapChain map, Viewport part)
    {
        commands.Clear();
        commands.Begin("Map: clear a lamp", _empty);
        commands.SetRenderTarget(map.TextureView, map.DepthStencilView);
        commands.SetViewport(part);
        commands.Draw(3);
        commands.End();
        commands.Submit();
    }

    /// <summary>Draws what the sky sees of the level from sixteen directions, when the level has changed.</summary>
    private TextureView DrawSkyShadows(ICommandList commands, ShadowPicture picture, LevelBounds bounds, CutLight? open, out Vector4 form)
    {
        // A ball around everything looks the same from everywhere. In steps, so that not every change makes all pixels others.
        var needed = bounds.Size.Length() * 0.5f + 0.1f;
        var step = MathF.Pow(2, MathF.Ceiling(MathF.Log2(needed)) - 3);
        var reach = MathF.Ceiling(needed / step + 0.9f) * step;
        var middle = new Vector3(Snapped(bounds.Center.X, step), Snapped(bounds.Center.Y, step), Snapped(bounds.Center.Z, step));
        form = new Vector4(middle, reach);
        var shows = (_geometry.Uploads, default(Axes) with { Right = middle }, new ShadowForm(Vector2.Zero, reach), open?.Section);
        if (picture.Shows == shows && picture.Map != null)
        {
            return picture.Map.TextureView;
        }

        const int Size = LookShaders.SkyPixels;
        var map = picture.Map ??= _factory.CreateSwapchain(new SwapChainDescriptor(Size * LookShaders.SkyInRow, Size * LookShaders.SkyWays / LookShaders.SkyInRow, true, false, SwapEffect.Discard, Format.R32Float));
        picture.Shows = shows;
        Drawn++;
        for (var i = 0; i < LookShaders.SkyWays; i++)
        {
            // The same as sky_way() and sees_sky() of LookShaders.
            var y = 1 - (i + 0.5f) / LookShaders.SkyWays * 0.95f;
            var (sin, cos) = MathF.SinCos(i * 2.39996323f);
            var forward = -new Vector3(cos * MathF.Sqrt(1 - y * y), y, sin * MathF.Sqrt(1 - y * y));
            var right = Vector3.Normalize(Vector3.Cross(forward, Math.Abs(forward.Y) > 0.99f ? new Vector3(0, 0, -1) : Vector3.UnitY));
            var up = Vector3.Cross(right, forward);
            var eye = middle - forward * (reach + 1);
            Draw(commands, map, new Viewport(i % LookShaders.SkyInRow * Size, i / LookShaders.SkyInRow * Size, Size, Size), i == 0, Pass,
                new ViewCut(right, up, forward, new Vector2(Vector3.Dot(middle, right), Vector3.Dot(middle, up)), reach), new Vector4(-forward, 0), Matrix.LookAtRH(eye, eye + forward, up),
                Matrix.OrthoOffCenterRH(-reach, reach, -reach, reach, 0, 2 * reach + 2), open);
        }

        map.Present();
        return map.TextureView;
    }

    private void Draw(ICommandList commands, ShadowPicture picture, Axes axes, ShadowForm form, CutLight? open)
    {
        if (picture.Shows == (_geometry.Uploads, axes, form, open?.Section) && picture.Map != null)
        {
            return;
        }

        var map = picture.Map ??= _factory.CreateSwapchain(new SwapChainDescriptor(Pixels, Pixels, true, false, SwapEffect.Discard, Format.R32Float));
        picture.Shows = (_geometry.Uploads, axes, form, open?.Section);
        Drawn++;
        var eye = axes.Right * form.Middle.X + axes.Up * form.Middle.Y + axes.Forward * axes.From;
        Draw(commands, map, new Viewport(0, 0, Pixels, Pixels), true, Pass, new ViewCut(axes.Right, axes.Up, axes.Forward, form.Middle, form.Half), new Vector4(-axes.Forward, 0),
            Matrix.LookAtRH(eye, eye + axes.Forward, axes.Up), Matrix.OrthoOffCenterRH(-form.Half, form.Half, -form.Half, form.Half, 0, axes.Range), open);
        map.Present();
    }

    /// <summary>Draws how far away everything is.</summary>
    /// <param name="commands">For a recording of its own, because the lists of what is seen are one for all.</param>
    /// <param name="map">What to draw into.</param>
    /// <param name="part">Which part of it.</param>
    /// <param name="isFirst">Whether to clear all of it before.</param>
    /// <param name="pass">What to draw.</param>
    /// <param name="cut">What can be seen.</param>
    /// <param name="eye">See the shaders for things.</param>
    /// <param name="view">The matrix.</param>
    /// <param name="projection">The other matrix.</param>
    /// <param name="open">See <see cref="DrawShadows" />.</param>
    private void Draw(ICommandList commands, ISwapChain map, Viewport part, bool isFirst, FacePass pass, ViewCut cut, Vector4 eye, Matrix view, Matrix projection, CutLight? open)
    {
        var pipelines = open?.Pipelines ?? _pipelines;
        var plane = open is { Section: var section } ? new Vector4(section.Normal, section.Distance) : default;
        _geometry.Things.Look(cut, _geometry.HasImage, false, false, true, false, true);
        var set = pipelines.Of(pass, true);
        var hand = new HandConstants { Matrices = new ModelViewProjection(Matrix.Identity, view, projection), Cut = plane };
        var things = new ThingConstants { View = view, Projection = projection, Eye = eye, Cut = plane };
        commands.Clear();
        if (isFirst)
        {
            commands.Begin("Map: clear shadows", null);
            commands.SetRenderTarget(map.TextureView, map.DepthStencilView);
            commands.ClearRenderTarget(map.TextureView, new Color4(0, 0, 0, 0));
            commands.ClearDepthStencil(map.DepthStencilView, 1, 0);
            commands.End();
        }

        Begin(set.Hand);
        commands.SetConstantBuffer(_handConstants, 0);
        commands.UpdateConstantBuffer(_handConstants, in hand);
        foreach (var blocks in _geometry.BlocksIn(cut, true))
        {
            blocks.Plain.DrawAll(commands);
            blocks.Skins.DrawAll(commands);
        }

        commands.End();
        _geometry.Things.DrawAllFaces(commands, () => Things(set.Boxes), () => Things(set.Others));
        if (_geometry.Grounds.Materials.Count > 0)
        {
            Begin(pipelines.Of(pass, true, true).Hand);
            commands.SetConstantBuffer(_groundConstants, 0);
            _geometry.Grounds.Draw(commands, cut, null, _groundConstants, new GroundConstants { View = view, Projection = projection, Cut = plane }, _geometry.Shapes.NumberOf);
            commands.End();
        }

        if (open is { } now)
        {
            // Without them the light would fall into every wall from above, and out of it on the other side. What is cut ends
            // a little before the plane, so the faces go in a little too, or light would come through the seam as bright dots.
            var closed = Matrix.Translation(now.Section.Normal * (ViewSection.Slack * -4)) * view;
            Begin(now.Faces);
            commands.SetConstantBuffer(now.Constants, 0);
            commands.UpdateConstantBuffer(now.Constants, new SectionConstants { View = closed, Projection = projection });
            now.Batch.DrawFaces(commands);
            commands.End();
        }

        commands.Begin("Map: back to the window", null);
        commands.SetRenderTarget(null, null);
        commands.End();
        commands.Submit();
        return;

        void Begin(IPipeline pipeline)
        {
            commands.Begin("Map: shadows", pipeline);
            commands.SetRenderTarget(map.TextureView, map.DepthStencilView);
            commands.SetViewport(part);
            commands.SetConstantBuffer(_frameConstants, 1);
            commands.UpdateConstantBuffer(_frameConstants, new FrameConstants());
            commands.SetStructuredBuffer(_geometry.Looks, 3);
        }

        Action<int> Things(IPipeline pipeline)
        {
            Begin(pipeline);
            commands.SetConstantBuffer(_thingConstants, 0);
            return first =>
            {
                things.First.X = first;
                commands.UpdateConstantBuffer(_thingConstants, in things);
            };
        }
    }
}

/// <summary>How the sun looks at the level.</summary>
/// <param name="Right">To the right in its picture.</param>
/// <param name="Up">Upwards in it.</param>
/// <param name="Forward">Where its light goes to.</param>
/// <param name="From">Where on that axis the light is counted from.</param>
/// <param name="Range">How far from there it is still counted.</param>
internal readonly record struct Axes(Vector3 Right, Vector3 Up, Vector3 Forward, float From, float Range);

/// <summary>The square that a picture of shadows covers, on the axes of the sun and in metres.</summary>
internal readonly record struct ShadowForm(Vector2 Middle, float Half);

/// <summary>A picture of shadows, and what it was drawn from.</summary>
internal sealed class ShadowPicture : IDisposable
{
    public ISwapChain? Map
    {
        get;
        set;
    }

    public (int, Axes, ShadowForm, ViewSection?) Shows
    {
        get;
        set;
    }

    public void Dispose()
    {
        Map?.Dispose();
        Map = null;
    }
}

/// <summary>The shadows of the sun in the whole level, and those of the strongest lamps.</summary>
internal sealed class LightPictures : IDisposable
{
    public ShadowPicture All
    {
        get;
    } = new();

    public LampPictures Lamps
    {
        get;
    } = new();

    /// <summary>What the sky sees, from all sides beside each other.</summary>
    public ShadowPicture Sky
    {
        get;
    } = new();

    public void Dispose()
    {
        All.Dispose();
        Lamps.Dispose();
        Sky.Dispose();
    }
}

/// <summary>What the lamps see, in one large picture: six squares beside each other for each of them. Every lamp keeps its place in it, whichever view asks.</summary>
internal sealed class LampPictures : IDisposable
{
    /// <summary>So many have a place, and so many of those a large one.</summary>
    public const int Most = 32, Large = 4;

    private const int LargePixels = 512, SmallPixels = 256;

    public const int Width = 6 * LargePixels;

    public ISwapChain? Map
    {
        get;
        set;
    }

    /// <summary>Where the lamps are that have been drawn.</summary>
    public Vector3?[] Places
    {
        get;
        set;
    } = [];

    /// <summary>When each was last needed, on the <see cref="Clock" />.</summary>
    public long[] UsedAt
    {
        get;
        set;
    } = [];

    public long Clock
    {
        get;
        set;
    }

    /// <summary>What of the level it shows.</summary>
    public (int, ViewSection?) Of
    {
        get;
        set;
    } = (-1, null);

    /// <summary>The large ones are below each other, and after them two small ones in each row. The shader counts in the same way.</summary>
    public static (int Left, int Top, int Pixels) PartOf(int slot)
    {
        return slot < Large ? (0, slot * LargePixels, LargePixels) : ((slot - Large) % 2 * 6 * SmallPixels, Large * LargePixels + (slot - Large) / 2 * SmallPixels, SmallPixels);
    }

    public static int HeightFor(int slots)
    {
        var (_, top, pixels) = PartOf(slots - 1);
        return top + pixels;
    }

    /// <summary>How far a square reaches one metre away: a little more than needed, so that the pixels around a place are always there.</summary>
    public static float HalfOf(int pixels)
    {
        return pixels / (pixels - 6f);
    }

    public void Dispose()
    {
        Map?.Dispose();
        (Map, Of) = (null, (-1, null));
    }
}

/// <summary>What it takes to draw the shadows of a level that is cut open.</summary>
/// <param name="Section">The plane.</param>
/// <param name="Pictures">Those of this view.</param>
/// <param name="Pipelines">For what is left of the level.</param>
/// <param name="Batch">The cut faces.</param>
/// <param name="Faces">What those are drawn with.</param>
/// <param name="Constants">For that.</param>
internal readonly record struct CutLight(ViewSection Section, LightPictures Pictures, LookPipelines Pipelines, SectionBatch Batch, IPipeline Faces, IConstantBuffer Constants);

/// <summary>What the shaders of a view need for <see cref="LookPass.WithLight" />.</summary>
internal record struct LightInView(IConstantBuffer Buffer, LightConstants Constants, TextureView Lamps, TextureView All, TextureView Near, TextureView Sky, TextureView SkyShadows)
{
    public LightConstants Constants = Constants;

    /// <summary>See <see cref="SolidTree" /> and <see cref="FaceLight" />. Null when nothing is there.</summary>
    public TextureView? Solids
    {
        readonly get;
        init;
    }

    public TextureView? Faces
    {
        readonly get;
        init;
    }

    public TextureView? Found
    {
        readonly get;
        init;
    }

    /// <summary>For a pass with <see cref="ScreenPass.WithSolids" />.</summary>
    public readonly void BindSolids(ICommandList commands, ISampler sampler)
    {
        commands.SetSampler(sampler, SolidShaders.Solids);
        commands.SetTexture(Solids ?? Lamps, SolidShaders.Solids);
        commands.SetSampler(sampler, SolidShaders.FaceLight);
        commands.SetTexture(Faces ?? Lamps, SolidShaders.FaceLight);
        commands.SetSampler(sampler, SolidShaders.FaceFound);
        commands.SetTexture(Found ?? Lamps, SolidShaders.FaceFound);
    }

    /// <summary>For the pipeline that was just begun.</summary>
    public readonly void Bind(ICommandList commands, ISampler sampler)
    {
        commands.SetConstantBuffer(Buffer, 2);
        commands.UpdateConstantBuffer(Buffer, Constants);
        commands.SetSampler(sampler, LookShaders.LampShadows);
        commands.SetTexture(Lamps, LookShaders.LampShadows);
        commands.SetSampler(sampler, LookShaders.AllShadows);
        commands.SetTexture(All, LookShaders.AllShadows);
        commands.SetSampler(sampler, LookShaders.NearShadows);
        commands.SetTexture(Near, LookShaders.NearShadows);
        commands.SetSampler(sampler, LookShaders.Sky);
        commands.SetTexture(Sky, LookShaders.Sky);
        commands.SetSampler(sampler, LookShaders.SkyShadows);
        commands.SetTexture(SkyShadows, LookShaders.SkyShadows);
    }
}
