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
/// </remarks>
internal sealed class LevelLight : IDisposable
{
    /// <summary>In pixels.</summary>
    private const int Pixels = 2048;

    // Half the width of the finer picture in metres, how far before the camera its middle is, and the steps in which it moves.
    private const float NearHalf = 24, NearAway = 14, NearStep = 4;

    private static readonly FacePass Pass = new() { Name = "shadows", Which = LookFaces.Solid, Shader = "out_color = vec4(depth, 0.0, 0.0, 1.0);" };

    private readonly ShadowPicture _all = new();
    private readonly IGraphicsFactory _factory;
    private readonly IConstantBuffer _frameConstants;
    private readonly LevelGeometry _geometry;
    private readonly IConstantBuffer _handConstants;
    private readonly IConstantBuffer _lightConstants;
    private readonly ILevelLights? _lights;
    private readonly LookPipelines _pipelines;
    private readonly IConstantBuffer _thingConstants;
    private readonly ITexture _nothing;
    private LevelLighting _lighting = LevelLighting.Default;
    private (LevelDocument? Document, int Version) _of;

    public LevelLight(IGraphicsFactory factory, LevelGeometry geometry, LookPipelines pipelines, ILevelLights? lights)
    {
        (_factory, _geometry, _pipelines, _lights) = (factory, geometry, pipelines, lights);
        _frameConstants = factory.CreateConstantBuffer(new FrameConstants());
        _handConstants = factory.CreateConstantBuffer(new HandConstants());
        _thingConstants = factory.CreateConstantBuffer(new ThingConstants());
        _lightConstants = factory.CreateConstantBuffer(new LightConstants());
        using var textures = factory.CreateTextureFactory();
        _nothing = textures.CreateTexture(1, 1, Format.R8G8B8A8UNorm);
        _nothing.SetData(new byte[4]);
    }

    /// <summary>What the level has. For tests.</summary>
    public LevelLighting Lighting => _lighting;

    /// <summary>How many pictures of shadows were drawn. For measuring and tests.</summary>
    public int Drawn
    {
        get;
        private set;
    }

    /// <summary>Follows the lights of the level, once per frame.</summary>
    public void Update(MapScene scene)
    {
        if (_lights != null && scene.Document is { } document && _of != (document, scene.Version))
        {
            _of = (document, scene.Version);
            _lighting = _lights.Of(document);
        }
    }

    /// <summary>Draws the shadows that a view needs, if they are not there yet.</summary>
    /// <param name="commands">For recordings of its own.</param>
    /// <param name="near">The finer picture of this view.</param>
    /// <param name="view">The view.</param>
    /// <returns>All that its shaders need.</returns>
    public LightInView DrawShadows(ICommandList commands, ShadowPicture near, MapView view)
    {
        var sun = _lighting.Sun;
        var lamps = Lamps(view);
        var constants = new LightConstants { Sun = new Vector4(sun.Towards, 0), SunColor = new Vector4(sun.Color, lamps.Count) };
        for (var i = 0; i < lamps.Count; i++)
        {
            constants.Lamps[i * 2] = new Vector4(lamps[i].Position, 0);
            constants.Lamps[i * 2 + 1] = new Vector4(lamps[i].Color, 0);
        }

        if (_geometry.SolidBounds is not { } bounds || sun.Color == Vector3.Zero)
        {
            return new LightInView(_lightConstants, constants, _nothing.View, _nothing.View);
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
        Draw(commands, _all, axes, all);
        constants.Sun.W = 1;
        (constants.ShadowRight, constants.ShadowTop, constants.ShadowForward) = (new Vector4(right, 0), new Vector4(up, 0), new Vector4(forward, -axes.From));
        constants.AllShadows = new Vector4(all.Middle.X, all.Middle.Y, all.Half, Pixels);
        if (view.IsFlat || all.Half <= NearHalf * 1.25f)
        {
            near.Dispose();
            return new LightInView(_lightConstants, constants, _all.Map!.TextureView, _nothing.View);
        }

        var middle = view.Camera.Position + view.Forward * NearAway;
        var close = new ShadowForm(new Vector2(Snapped(Vector3.Dot(middle, right), NearStep), Snapped(Vector3.Dot(middle, up), NearStep)), NearHalf);
        Draw(commands, near, axes, close);
        constants.NearShadows = new Vector4(close.Middle.X, close.Middle.Y, close.Half, Pixels);
        return new LightInView(_lightConstants, constants, _all.Map!.TextureView, near.Map!.TextureView);
    }

    public void Dispose()
    {
        _all.Dispose();
        _nothing.Dispose();
        _frameConstants.Dispose();
        _handConstants.Dispose();
        _thingConstants.Dispose();
        _lightConstants.Dispose();
    }

    private static float Snapped(float number, float step)
    {
        return MathF.Round(number / step) * step;
    }

    // Every pixel is lit by every lamp, so there is a limit: those that are brightest where the camera is.
    private IReadOnlyList<LevelLamp> Lamps(MapView view)
    {
        if (_lighting.Lamps.Count <= LookShaders.MostLamps)
        {
            return _lighting.Lamps;
        }

        var eye = view.IsFlat ? view.Camera.Target : view.Camera.Position;
        return [.. _lighting.Lamps.OrderByDescending(lamp => (lamp.Color.X + lamp.Color.Y + lamp.Color.Z) / (1 + Vector3.DistanceSquared(lamp.Position, eye))).Take(LookShaders.MostLamps)];
    }

    private void Draw(ICommandList commands, ShadowPicture picture, Axes axes, ShadowForm form)
    {
        if (picture.Shows == (_geometry.Changes, axes, form) && picture.Map != null)
        {
            return;
        }

        var map = picture.Map ??= _factory.CreateSwapchain(new SwapChainDescriptor(Pixels, Pixels, true, false, SwapEffect.Discard, Format.R32Float));
        picture.Shows = (_geometry.Changes, axes, form);
        Drawn++;
        var cut = new ViewCut(axes.Right, axes.Up, axes.Forward, form.Middle, form.Half);
        _geometry.Things.Look(cut, _geometry.HasImage, false, false, true, false, true);
        var set = _pipelines.Of(Pass, true);
        var eye = axes.Right * form.Middle.X + axes.Up * form.Middle.Y + axes.Forward * axes.From;
        var (viewMatrix, projection) = (Matrix.LookAtRH(eye, eye + axes.Forward, axes.Up), Matrix.OrthoOffCenterRH(-form.Half, form.Half, -form.Half, form.Half, 0, axes.Range));
        var hand = new HandConstants { Matrices = new ModelViewProjection(Matrix.Identity, viewMatrix, projection) };
        var things = new ThingConstants { View = viewMatrix, Projection = projection, Eye = new Vector4(-axes.Forward, 0) };
        commands.Clear();
        commands.Begin("Map: clear shadows", null);
        commands.SetRenderTarget(map.TextureView, map.DepthStencilView);
        commands.ClearRenderTarget(map.TextureView, new Color4(0, 0, 0, 0));
        commands.ClearDepthStencil(map.DepthStencilView, 1, 0);
        commands.End();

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

        commands.Begin("Map: back to the window", null);
        commands.SetRenderTarget(null, null);
        commands.End();
        commands.Submit();
        map.Present();
        return;

        void Begin(IPipeline pipeline)
        {
            commands.Begin("Map: shadows", pipeline);
            commands.SetRenderTarget(map.TextureView, map.DepthStencilView);
            commands.SetViewport(new Viewport(0, 0, Pixels, Pixels));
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

    public (int, Axes, ShadowForm) Shows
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

/// <summary>What the shaders of a view need for <see cref="LookPass.WithLight" />.</summary>
internal readonly record struct LightInView(IConstantBuffer Buffer, LightConstants Constants, TextureView All, TextureView Near)
{
    /// <summary>For the pipeline that was just begun.</summary>
    public void Bind(ICommandList commands, ISampler sampler)
    {
        commands.SetConstantBuffer(Buffer, 2);
        commands.UpdateConstantBuffer(Buffer, Constants);
        commands.SetSampler(sampler, LookShaders.AllShadows);
        commands.SetTexture(All, LookShaders.AllShadows);
        commands.SetSampler(sampler, LookShaders.NearShadows);
        commands.SetTexture(Near, LookShaders.NearShadows);
    }
}
