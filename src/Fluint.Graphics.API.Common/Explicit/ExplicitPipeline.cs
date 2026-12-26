//
// ExplicitPipeline.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common.Explicit;

/// <summary>
///     Everything a native pipeline object is built from besides the shaders. Metal and Vulkan compile shaders
///     together with this, so a different value means a different object.
/// </summary>
public readonly record struct PipelineKey(
    BlendState Blend,
    DepthStencilState DepthStencil,
    RasterizerState Rasterizer,
    PrimitiveTopology Topology,
    ExplicitInputLayout Layout,
    int VertexStride,
    int ColorCount,
    uint Color0,
    uint Color1,
    uint Color2,
    uint Color3,
    uint DepthFormat,
    int Samples)
{
    public uint ColorFormat(int index)
    {
        return index switch
        {
            0 => Color0,
            1 => Color1,
            2 => Color2,
            _ => Color3
        };
    }

    public static PipelineKey For(DrawState state, ExplicitTextureView[] colors, ExplicitTextureView depth)
    {
        return new PipelineKey(state.Blend, state.DepthStencil, state.Rasterizer, state.Topology, state.Layout,
            state.Layout.Elements.Count == 0 ? 0 : state.VertexBuffer.VertexStride, colors.Length, At(0), At(1), At(2),
            At(3), depth?.NativeFormat ?? 0, colors.Length > 0 ? colors[0].Samples : depth?.Samples ?? 1);

        uint At(int index)
        {
            return index < colors.Length ? colors[index].NativeFormat : 0;
        }
    }
}

/// <summary>
///     The contract's pipeline: shaders plus default state. The native objects behind it are built the first time a
///     combination of state and target formats is drawn with, and kept.
/// </summary>
public abstract class ExplicitPipeline : BackendPipeline
{
    private readonly List<UniformBlock> _uniformBlocks = [];
    private readonly Dictionary<PipelineKey, ulong> _variants = [];

    protected ExplicitPipeline(ExplicitDevice device, ExplicitShader vertexShader, ExplicitShader pixelShader,
        IInputLayout inputLayout, IBlendState blendState, IDepthStencilState depthStencilState,
        IRasterizerState rasterizerState, Viewport viewport, PrimitiveTopology primitiveTopology)
        : base(device, vertexShader, pixelShader, blendState, depthStencilState, rasterizerState, viewport,
            primitiveTopology)
    {
        try
        {
            Layout = (inputLayout ?? vertexShader.InputLayout) as ExplicitInputLayout ??
                     throw new ArgumentException("The input layout was not created by this backend.");

            ShaderCompiler.CheckInterface(device.BackendName, vertexShader.Name, vertexShader.Compiled,
                pixelShader.Name, pixelShader.Compiled);

            CollectBindings(vertexShader.Compiled, pixelShader.Compiled);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public ExplicitInputLayout Layout
    {
        get;
    }

    public override IInputLayout InputLayout => Layout;

    public override IReadOnlyList<UniformBlock> UniformBlocks => _uniformBlocks;

    /// <summary>
    ///     What either stage reads, without duplicates.
    /// </summary>
    public IReadOnlyList<ShaderBinding> Bindings
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<int> TextureSlots
    {
        get;
        private set;
    } = [];

    public ulong GetVariant(in PipelineKey key)
    {
        lock (_variants)
        {
            if (!_variants.TryGetValue(key, out var variant))
            {
                variant = CreateVariant(key);
                _variants.Add(key, variant);
            }

            return variant;
        }
    }

    public override void Prepare(IReadOnlyList<TextureView> colors, TextureView depth, int vertexStride)
    {
        ArgumentNullException.ThrowIfNull(colors);
        GetVariant(new PipelineKey(Blend, DepthStencil, Rasterizer, PrimitiveTopology, Layout, Layout.Elements.Count == 0 ? 0 : vertexStride, colors.Count, At(0), At(1), At(2), At(3),
            (depth as ExplicitTextureView)?.NativeFormat ?? 0, colors.Count > 0 ? colors[0].Samples : depth?.Samples ?? 1));

        uint At(int index)
        {
            return index < colors.Count ? ((ExplicitTextureView)colors[index]).NativeFormat : 0;
        }
    }

    protected abstract ulong CreateVariant(in PipelineKey key);

    /// <summary>
    ///     Deletes one object made by <see cref="CreateVariant" />; the GPU is done with it.
    /// </summary>
    protected abstract void DestroyVariant(ulong variant);

    protected override void Release()
    {
        var device = (ExplicitDevice)Device;
        foreach (var variant in _variants.Values)
        {
            device.Retire(() => DestroyVariant(variant));
        }

        _variants.Clear();
    }

    private void CollectBindings(CompiledShader vertex, CompiledShader pixel)
    {
        var bindings = new List<ShaderBinding>();
        var textures = new List<int>();

        foreach (var shader in new[] { vertex, pixel })
        {
            foreach (var binding in shader.Bindings)
            {
                var known = bindings.FindIndex(other => other.Binding == binding.Binding);
                if (known >= 0)
                {
                    // Both stages read the slot. If they disagree about its size, the larger one counts.
                    if (binding.SizeInBytes > bindings[known].SizeInBytes)
                    {
                        bindings[known] = binding;
                    }

                    continue;
                }

                bindings.Add(binding);

                if (binding.Kind == BindingKind.Texture)
                {
                    textures.Add(binding.Slot);
                }
            }
        }

        foreach (var binding in bindings)
        {
            if (binding.Kind == BindingKind.ConstantBuffer)
            {
                _uniformBlocks.Add(new UniformBlock(binding.Name, binding.Slot, binding.SizeInBytes));
            }
        }

        Bindings = bindings;
        TextureSlots = textures;
    }
}
