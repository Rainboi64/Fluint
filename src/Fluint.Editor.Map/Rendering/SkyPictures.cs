//
// SkyPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What <see cref="Atmosphere" /> has calculated for the sky of a level, on the graphics card. Nothing is there before a level has a sky.</summary>
internal sealed class SkyPictures(IGraphicsFactory factory) : IDisposable
{
    private readonly List<IDisposable> _owned = [];
    private (ITexture Often, ITexture Sky, ITexture All)? _pictures;
    private (IPipeline Often, IPipeline Sky, IPipeline All) _pipelines;
    private IConstantBuffer? _constants;
    private ISampler? _smooth;
    private (LevelSun, SkyLight)? _of;

    /// <summary>How often it was calculated. For tests.</summary>
    public int Calculated
    {
        get;
        private set;
    }

    /// <summary>The picture for a sun and a sky. It is only calculated when one of them has changed.</summary>
    public TextureView Of(ICommandList commands, LevelSun sun, SkyLight sky)
    {
        // Only how high the sun is counts, and not where: the picture is turned to it.
        var height = Math.Clamp(sun.Towards.Y, -1, 1);
        var wanted = (sun with { Towards = new Vector3(0, height, 0), Size = 0 }, sky);
        var (often, only, all) = _pictures ??= Create();
        if (_of == wanted)
        {
            return all.View;
        }

        _of = wanted;
        Calculated++;
        var numbers = new SkyConstants
        {
            Height = new Vector4(height, MathF.Sqrt(Math.Max(1 - height * height, 0)), sky.Haze, 0), Before = new Vector4(sun.Color * Atmosphere.Before(sky.Haze) * sky.Strength, 0)
        };
        commands.Clear();
        Draw(_pipelines.Often, often, null);
        Draw(_pipelines.Sky, only, often);
        Draw(_pipelines.All, all, only);
        commands.Begin("Map: back to the window", null);
        commands.SetRenderTarget(null, null);
        commands.End();
        commands.Submit();
        return all.View;

        void Draw(IPipeline pipeline, ITexture into, ITexture? from)
        {
            commands.Begin("Map: sky", pipeline);
            commands.SetRenderTargets([into.View], null!);
            commands.SetViewport(new Viewport(0, 0, into.View.Width, into.View.Height));
            commands.SetConstantBuffer(_constants!, 0);
            commands.UpdateConstantBuffer(_constants!, in numbers);
            if (from != null)
            {
                commands.SetSampler(_smooth, 5);
                commands.SetTexture(from.View, 5);
            }

            commands.Draw(3);
            commands.End();
        }
    }

    /// <summary>Gives the memory back when the level has no sky any more.</summary>
    public void Forget()
    {
        foreach (var item in Enumerable.Reverse(_owned))
        {
            item.Dispose();
        }

        _owned.Clear();
        (_pictures, _of) = (null, null);
    }

    public void Dispose()
    {
        Forget();
    }

    private (ITexture, ITexture, ITexture) Create()
    {
        _constants = Own(factory.CreateConstantBuffer(new SkyConstants()));
        _smooth = Own(factory.CreateSampler(TextureAddressMode.Clamp, TextureAddressMode.Clamp, Filter.Linear, ComparisonFunction.Never));
        var vertex = Own(factory.CreateShader(ShaderStage.Vertex, LookShaders.ScreenVertex, VertexType.Unknown, []));
        var blend = Own(factory.CreateBlendState(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add));
        var depth = Own(factory.CreateDepthStencilState(false, false, ComparisonFunction.Always));
        var raster = Own(factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false));
        _pipelines = (Pipeline(Atmosphere.OftenPixel), Pipeline(Atmosphere.SkyPixel), Pipeline(Atmosphere.AllPixel));
        using var textures = factory.CreateTextureFactory();
        return (Own(textures.CreateRenderTarget(Atmosphere.Often, Atmosphere.Often, Format.R16G16B16A16Float, 1)), Own(textures.CreateRenderTarget(Atmosphere.Width, 128, Format.R16G16B16A16Float, 1)),
            Own(textures.CreateRenderTarget(Atmosphere.Width, Atmosphere.Height, Format.R16G16B16A16Float, 1)));

        IPipeline Pipeline(string pixel)
        {
            return Own(factory.CreatePipeline(vertex, Own(factory.CreateShader(ShaderStage.Pixel, pixel, VertexType.Unknown, [])), vertex.InputLayout, blend, depth, raster, new Viewport(0, 0, 1, 1),
                PrimitiveTopology.TriangleList));
        }
    }

    private T Own<T>(T made) where T : IDisposable
    {
        _owned.Add(made);
        return made;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SkyConstants
    {
        public Vector4 Height, Before;
    }
}
