//
// MetalResources.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Runtime.InteropServices;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Graphics.API.Common.MacOS;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using SharpMetal.Foundation;
using SharpMetal.Metal;

namespace Fluint.Graphics.API.Metal;

internal sealed class MetalBuffer : BackingBuffer
{
    public MetalBuffer(MTLDevice device, int capacity) : base(capacity)
    {
        // Shared memory is one piece of memory for CPU and GPU, which is what Apple Silicon has anyway.
        Native = device.NewBuffer((ulong)capacity, MTLResourceOptions.ResourceStorageModeShared);
        if (Native.NativePtr == 0)
        {
            throw new EngineApiException("Metal", $"could not allocate a buffer of {capacity} bytes");
        }

        Mapped = Native.Contents;
    }

    public MTLBuffer Native
    {
        get;
    }

    public override void Destroy()
    {
        ObjC.Release(Native.NativePtr);
    }
}

internal sealed class MetalTextureView : ExplicitTextureView
{
    public MetalTextureView(MetalDevice device, GraphicsResource owner, MTLTexture native, TextureViewType type,
        int width, int height, Format format, MTLPixelFormat nativeFormat, MTLSamplerState sampler, int samples = 1,
        MTLTexture drawn = default)
        : base(device, owner, type, width, height, format, (uint)nativeFormat, samples)
    {
        Native = native;
        _drawn = drawn;
        Sampler = sampler;
    }

    public MTLTexture Native
    {
        get;
        set;
    }

    private readonly MTLTexture _drawn;

    /// <summary>
    ///     What a pass draws into: the texture itself, or the one with several samples for every pixel.
    /// </summary>
    public MTLTexture Drawn => _drawn.NativePtr != 0 ? _drawn : Native;

    /// <summary>
    ///     How the texture is read when the command list sets no sampler.
    /// </summary>
    public MTLSamplerState Sampler
    {
        get;
    }
}

internal sealed class MetalTexture : GraphicsResource, ITexture, IDepthBuffer
{
    private readonly TextureDescription _description;
    private readonly MetalDevice _device;
    private readonly MTLTexture _native;
    private readonly MTLTexture _samples;
    private readonly MetalTextureView _view;

    public MetalTexture(MetalDevice device, in TextureDescription description) : base(device)
    {
        _device = device;
        _description = description;

        try
        {
            description.Validate();

            var format = description.Format.ToMetal();
            var usage = MTLTextureUsage.Unknown;

            if (description.Usage.HasFlag(TextureViewType.ShaderResource))
            {
                usage |= MTLTextureUsage.ShaderRead;
            }

            if ((description.Usage & (TextureViewType.RenderTarget | TextureViewType.DepthStencil)) != 0)
            {
                usage |= MTLTextureUsage.RenderTarget;
            }

            var descriptor = new MTLTextureDescriptor
            {
                TextureType = MTLTextureType.Type2D,
                PixelFormat = format,
                Width = (ulong)description.Width,
                Height = (ulong)description.Height,
                MipmapLevelCount = (ulong)description.MipLevels,
                Usage = usage,

                // Only the GPU touches the texture, which lets it use its own compressed layout.
                StorageMode = MTLStorageMode.Private
            };

            using var owner = descriptor;
            _native = device.Native.NewTexture(descriptor);
            if (_native.NativePtr == 0)
            {
                throw new EngineApiException("Metal",
                    $"could not create a {description.Width}x{description.Height} {description.Format} texture");
            }

            if (description.Samples > 1)
            {
                descriptor.TextureType = MTLTextureType.Type2DMultisample;
                descriptor.SampleCount = (ulong)description.Samples;
                descriptor.Usage = MTLTextureUsage.RenderTarget;
                _samples = device.Native.NewTexture(descriptor);
                if (_samples.NativePtr == 0)
                {
                    throw new EngineApiException("Metal", $"could not create a {description.Width}x{description.Height} {description.Format} texture with {description.Samples} samples");
                }
            }

            _view = new MetalTextureView(device, this, _native, description.Usage, description.Width,
                description.Height, description.Format, format,
                device.Sampler(description.AddressMode, description.AddressMode, description.Filter,
                    ComparisonFunction.Never), description.Samples, _samples);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int Width => _description.Width;

    public int Height => _description.Height;

    public Format Format => _description.Format;

    public TextureView View => _view;

    public void SetData<T>(T[] data) where T : unmanaged
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);

        var bytes = MemoryMarshal.AsBytes<T>(data);
        var size = _description.CheckUploadSize(bytes.Length);
        _device.UploadTexture(_native, bytes[..size], 0, Width, Height, _description.HasMipMaps);
    }

    public void SetRows<T>(T[] data, int first, int count) where T : unmanaged
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);
        var bytes = MemoryMarshal.AsBytes<T>(data);
        var (from, size) = _description.CheckRows(bytes.Length, first, count);
        _device.UploadTexture(_native, bytes.Slice(from, size), first, Width, count, false);
    }

    protected override void Release()
    {
        if (_view != null)
        {
            _device.ForgetView(_view);
        }

        if (_native.NativePtr != 0)
        {
            _device.Retire(() => ObjC.Release(_native.NativePtr));
        }

        if (_samples.NativePtr != 0)
        {
            _device.Retire(() => ObjC.Release(_samples.NativePtr));
        }
    }
}

internal sealed class MetalSampler : GraphicsResource, ISampler
{
    public MetalSampler(MetalDevice device, TextureAddressMode addressModeU, TextureAddressMode addressModeV,
        Filter filter, ComparisonFunction comparisonFunction) : base(device)
    {
        AddressModeU = addressModeU;
        AddressModeV = addressModeV;
        Filter = filter;
        ComparisonFunction = comparisonFunction;
        Native = device.Sampler(addressModeU, addressModeV, filter, comparisonFunction);
    }

    public MTLSamplerState Native
    {
        get;
    }

    public TextureAddressMode AddressModeU
    {
        get;
    }

    public TextureAddressMode AddressModeV
    {
        get;
    }

    public Filter Filter
    {
        get;
    }

    public ComparisonFunction ComparisonFunction
    {
        get;
    }

    protected override void Release()
    {
        // The native object belongs to the device's cache.
    }
}

internal sealed class MetalShader : ExplicitShader
{
    private readonly MetalDevice _device;
    private FunctionObject _function;

    public MetalShader(MetalDevice device) : base(device)
    {
        _device = device;
    }

    public MTLFunction Function => _function.Native;

    public override void Dispose()
    {
        _function?.Dispose();
        InputLayout?.Dispose();
    }

    protected override void CreateModule(ShaderStage stage)
    {
        foreach (var binding in Compiled.Bindings)
        {
            if (binding.Kind != BindingKind.Texture && binding.Binding >= MetalDevice.VertexBufferIndex)
            {
                throw new EngineApiException(_device.BackendName,
                    $"{Name}: structured buffer slot {binding.Slot} is not available in Metal, the highest is {MetalDevice.VertexBufferIndex - ShaderBinding.StructuredBufferOffset - 1}");
            }
        }

        var source = ShaderCompiler.ToMetal(_device.BackendName, Name, stage, Compiled);

        using (ObjC.Pool())
        {
            // Without PreserveInvariance Metal does not do what the shaders ask for: see ShaderText.
            using var options = new MTLCompileOptions { PreserveInvariance = true };
            var error = new NSError(0);
            var library = _device.Native.NewLibrary(source, options, ref error);

            if (library.NativePtr == 0)
            {
                throw new EngineApiException(_device.BackendName,
                    $"{Name} failed to compile as Metal:\n{error.LocalizedDescription}\n{source}");
            }

            // SPIRV-Cross renames "main", which is not a legal name for a Metal function.
            _function = new FunctionObject(_device, library.NewFunction("main0"));
            ObjC.Release(library.NativePtr);
        }
    }

    private sealed class FunctionObject : GraphicsResource
    {
        public FunctionObject(MetalDevice device, MTLFunction native) : base(device)
        {
            Native = native;
        }

        public MTLFunction Native
        {
            get;
        }

        protected override void Release()
        {
            // Only needed to build pipelines, which keep what they need of it.
            ObjC.Release(Native.NativePtr);
        }
    }
}

internal sealed class MetalPipeline : ExplicitPipeline
{
    private readonly MetalDevice _device;
    private readonly string _name;
    private readonly MetalShader _pixelShader;
    private readonly MetalShader _vertexShader;

    public MetalPipeline(MetalDevice device, MetalShader vertexShader, MetalShader pixelShader,
        IInputLayout inputLayout, IBlendState blendState, IDepthStencilState depthStencilState,
        IRasterizerState rasterizerState, Viewport viewport, PrimitiveTopology primitiveTopology)
        : base(device, vertexShader, pixelShader, inputLayout, blendState, depthStencilState, rasterizerState,
            viewport, primitiveTopology)
    {
        _device = device;
        _vertexShader = vertexShader;
        _pixelShader = pixelShader;
        _name = $"{vertexShader.Name} + {pixelShader.Name}";
    }

    protected override ulong CreateVariant(in PipelineKey key)
    {
        using (ObjC.Pool())
        {
            var descriptor = new MTLRenderPipelineDescriptor();
            using var descriptorOwner = descriptor;
            descriptor.Label = _name;
            descriptor.VertexFunction = _vertexShader.Function;
            descriptor.FragmentFunction = _pixelShader.Function;
            descriptor.RasterSampleCount = (ulong)key.Samples;

            for (var i = 0; i < key.ColorCount; i++)
            {
                var target = descriptor.ColorAttachments.Object((ulong)i);
                target.PixelFormat = (MTLPixelFormat)key.ColorFormat(i);
                target.BlendingEnabled = key.Blend.IsBlendEnabled;

                if (key.Blend.IsBlendEnabled)
                {
                    target.SourceRGBBlendFactor = key.Blend.SourceBlend.ToMetal();
                    target.DestinationRGBBlendFactor = key.Blend.DestinationBlend.ToMetal();
                    target.RgbBlendOperation = key.Blend.BlendOperation.ToMetal();
                    target.SourceAlphaBlendFactor = key.Blend.SourceAlphaBlend.ToMetal();
                    target.DestinationAlphaBlendFactor = key.Blend.DestinationAlphaBlend.ToMetal();
                    target.AlphaBlendOperation = key.Blend.BlendOperationAlpha.ToMetal();
                }
            }

            if (key.DepthFormat != 0)
            {
                descriptor.DepthAttachmentPixelFormat = (MTLPixelFormat)key.DepthFormat;
                if (key.DepthFormat == (uint)MTLPixelFormat.Depth32FloatStencil8)
                {
                    descriptor.StencilAttachmentPixelFormat = (MTLPixelFormat)key.DepthFormat;
                }
            }

            using var vertices = new MTLVertexDescriptor();
            if (key.Layout.Elements.Count > 0)
            {
                foreach (var element in key.Layout.Elements)
                {
                    var attribute = vertices.Attributes.Object((ulong)element.Location);
                    attribute.Format = element.Format.ToMetalVertex();
                    attribute.Offset = (ulong)element.Offset;
                    attribute.BufferIndex = MetalDevice.VertexBufferIndex;
                }

                var buffer = vertices.Layouts.Object(MetalDevice.VertexBufferIndex);
                buffer.Stride = (ulong)key.VertexStride;
                buffer.StepFunction = MTLVertexStepFunction.PerVertex;
                buffer.StepRate = 1;
                descriptor.VertexDescriptor = vertices;
            }

            var error = new NSError(0);
            var pipeline = _device.Native.NewRenderPipelineState(descriptor, ref error);

            if (pipeline.NativePtr == 0)
            {
                throw new EngineApiException(_device.BackendName,
                    $"{_name}: Metal could not build the pipeline: {error.LocalizedDescription}");
            }

            return (ulong)pipeline.NativePtr;
        }
    }

    protected override void DestroyVariant(ulong variant)
    {
        ObjC.Release((nint)variant);
    }
}
