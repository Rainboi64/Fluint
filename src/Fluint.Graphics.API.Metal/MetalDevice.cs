//
// MetalDevice.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Graphics.API.Common.MacOS;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using SharpMetal.Metal;
using SharpMetal.QuartzCore;

[assembly: SupportedOSPlatform("macos")]
[assembly: GraphicsBackend("Metal", Platforms = ["macos"], Priority = 5)]

namespace Fluint.Graphics.API.Metal;

/// <summary>
///     The Metal backend, Apple's own API and the one OpenGL and Vulkan calls end up in on a Mac.
///     <para>
///         The objects involved: a command queue takes command buffers; a command buffer is filled through
///         encoders, one per render pass or group of copies; once committed, the GPU works through it on its own.
///     </para>
/// </summary>
public sealed class MetalDevice : ExplicitDevice
{
    /// <summary>
    ///     Where the vertex buffer is bound. Metal numbers vertex buffers together with all others, so it gets the
    ///     last index, out of the way of the shader's own.
    /// </summary>
    internal const int VertexBufferIndex = 30;

    private readonly record struct SamplerKey(
        TextureAddressMode U,
        TextureAddressMode V,
        Filter Filter,
        ComparisonFunction Comparison);

    private readonly Dictionary<DepthStencilState, MTLDepthStencilState> _depthStates = [];
    private readonly Dictionary<SamplerKey, MTLSamplerState> _samplers = [];
    private readonly MTLCommandBuffer[] _submitted = new MTLCommandBuffer[SlotCount];

    private MetalTextureView _backBuffer;
    private MTLCommandBuffer _commands;
    private MTLDepthStencilState _boundDepthState;
    private ulong _boundPipeline;
    private RasterizerState _boundRasterizer;
    private CAMetalDrawable _drawable;
    private MTLRenderCommandEncoder _encoder;
    private string _error;
    private bool _hasDepth;
    private ExplicitTextureView[] _passColors = [];
    private ExplicitTextureView _passDepth;
    private CAMetalLayer _layer;
    private MTLCommandQueue _queue;
    private double _gpuMilliseconds;
    private readonly double[] _slotMilliseconds = new double[SlotCount];
    private NativeWindow _window;
    private int _layerHeight;
    private int _layerWidth;

    public MetalDevice(ModulePacket packet) : base(packet)
    {
    }

    public override string BackendName => "Metal";

    public override double GpuMilliseconds => _gpuMilliseconds;

    public override long GpuMemory => Native.NativePtr == 0 ? 0 : (long)Native.CurrentAllocatedSize;

    internal MTLDevice Native
    {
        get;
        private set;
    }

    public override BackendTextureView BackBuffer => _backBuffer;

    #region Window

    public override unsafe void AttachWindow(NativeWindow window)
    {
        using var pool = ObjC.Pool();

        Native = MTLDevice.CreateSystemDefaultDevice();
        if (Native.NativePtr == 0)
        {
            throw new EngineApiException(BackendName, "this machine has no Metal device");
        }

        _queue = Native.NewCommandQueue();
        _window = window;
        _layer = new CAMetalLayer(ObjC.AttachMetalLayer(GLFW.GetCocoaWindow(window.WindowPtr)))
        {
            Device = Native,
            PixelFormat = MTLPixelFormat.BGRA8Unorm,
            FramebufferOnly = !IsBackBufferReadable,
            MaximumDrawableCount = SlotCount
        };

        Logger?.Information("[{0}] {1}", BackendName, Native.Name.ToString());
    }

    public override unsafe void BeginFrame(Color4 clearColor)
    {
        using var pool = ObjC.Pool();

        GLFW.GetFramebufferSize(_window.WindowPtr, out var width, out var height);
        width = Math.Max(width, 1);
        height = Math.Max(height, 1);

        if (width != _layerWidth || height != _layerHeight)
        {
            _layerWidth = width;
            _layerHeight = height;
            ObjC.SetDrawableSize(_layer.NativePtr, width, height);
        }

        SetRenderTargets([], null);

        // Waits when every image is still on its way to the screen, which is what paces the loop. It gives up after
        // a second and returns nothing, for example while the window is completely covered.
        _drawable = _layer.NextDrawable;

        if (_drawable.NativePtr == 0)
        {
            // Draw the frame anyway, into a texture nobody sees, so the rest of the program need not know.
            _spareTarget?.Dispose();
            _spareTarget = new MetalTexture(this, new TextureDescription(width, height, Format.R8G8B8A8UNorm,
                Filter.Nearest, TextureAddressMode.Clamp, false, TextureViewType.RenderTarget));
            _backBuffer = (MetalTextureView)_spareTarget.View;
        }
        else
        {
            ObjC.Retain(_drawable.NativePtr);
            _backBuffer = new MetalTextureView(this, null, _drawable.Texture, TextureViewType.RenderTarget, width,
                height, Format.R8G8B8A8UNorm, MTLPixelFormat.BGRA8Unorm, default);
        }

        ClearColor(null, clearColor);
    }

    private MetalTexture _spareTarget;

    public override void EndFrame()
    {
        using var pool = ObjC.Pool();

        FinishPasses();

        if (_drawable.NativePtr != 0)
        {
            // Shown as soon as the GPU has finished drawing it.
            Commands().PresentDrawable(_drawable);
            ForgetView(_backBuffer);

            var shown = _drawable.NativePtr;
            Retire(() => ObjC.Release(shown));
            _drawable = default;
        }

        _backBuffer = null;
        Flush(false);
    }

    public override void SetVSync(bool enabled)
    {
        _layer.DisplaySyncEnabled = enabled;
    }

    #endregion

    #region Submission

    private MTLCommandBuffer Commands()
    {
        if (_commands.NativePtr == 0)
        {
            using var pool = ObjC.Pool();
            _commands = _queue.CommandBuffer();
            ObjC.Retain(_commands.NativePtr);
        }

        return _commands;
    }

    protected override void SubmitCommands(int slot)
    {
        if (_commands.NativePtr == 0)
        {
            return;
        }

        _commands.Commit();
        _submitted[slot] = _commands;
        _commands = default;
    }

    protected override void WaitForSlot(int slot)
    {
        var commands = _submitted[slot];
        if (commands.NativePtr == 0)
        {
            return;
        }

        using var pool = ObjC.Pool();
        commands.WaitUntilCompleted();
        _slotMilliseconds[slot] = ObjC.GpuSeconds(commands.NativePtr) * 1000;
        _gpuMilliseconds += _slotMilliseconds[slot];

        if (commands.Status == MTLCommandBufferStatus.Error)
        {
            _error ??= commands.Error.LocalizedDescription.ToString();
        }

        ObjC.Release(commands.NativePtr);
        _submitted[slot] = default;
    }

    protected override bool IsSlotDone(int slot)
    {
        return _submitted[slot].NativePtr == 0 || _submitted[slot].Status is MTLCommandBufferStatus.Completed or MTLCommandBufferStatus.Error;
    }

    protected override double MillisecondsOf(int slot)
    {
        return _slotMilliseconds[slot];
    }

    public override void ThrowOnError(string where)
    {
        if (_error == null)
        {
            return;
        }

        var error = _error;
        _error = null;
        throw new EngineApiException(BackendName, $"{where}: the GPU reported: {error}");
    }

    protected override void DisposeDevice()
    {
        if (_queue.NativePtr == 0)
        {
            return;
        }

        if (_drawable.NativePtr != 0)
        {
            ObjC.Release(_drawable.NativePtr);
            _drawable = default;
        }

        base.DisposeDevice();

        foreach (var state in _depthStates.Values)
        {
            ObjC.Release(state.NativePtr);
        }

        foreach (var sampler in _samplers.Values)
        {
            ObjC.Release(sampler.NativePtr);
        }

        ObjC.Release(_layer.NativePtr);
        ObjC.Release(_queue.NativePtr);
        ObjC.Release(Native.NativePtr);
        _queue = default;
    }

    #endregion

    #region Resources

    protected override BackingBuffer CreateBackingBuffer(int capacity)
    {
        return new MetalBuffer(Native, capacity);
    }

    public override ITexture CreateTexture(in TextureDescription description)
    {
        using var pool = ObjC.Pool();
        return new MetalTexture(this, description);
    }

    public override IDepthBuffer CreateDepthBuffer(int width, int height, Format format, int samples = 1)
    {
        if (!TextureFormats.IsDepth(format))
        {
            throw new ArgumentException($"{format} is not a depth format.", nameof(format));
        }

        using var pool = ObjC.Pool();
        return new MetalTexture(this, new TextureDescription(width, height, format, Filter.Nearest,
            TextureAddressMode.Clamp, false, TextureViewType.DepthStencil, samples));
    }

    /// <summary>
    ///     Sampler objects are small and there are only a few different ones, so they are made once and shared.
    /// </summary>
    internal MTLSamplerState Sampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV, Filter filter,
        ComparisonFunction comparison)
    {
        var key = new SamplerKey(addressModeU, addressModeV, filter, comparison);
        if (_samplers.TryGetValue(key, out var sampler))
        {
            return sampler;
        }

        var minMag = filter is Filter.Linear or Filter.Anisotropic
            ? MTLSamplerMinMagFilter.Linear
            : MTLSamplerMinMagFilter.Nearest;

        using var descriptor = new MTLSamplerDescriptor
        {
            SAddressMode = addressModeU.ToMetal(),
            TAddressMode = addressModeV.ToMetal(),
            MinFilter = minMag,
            MagFilter = minMag,

            // Matches the OpenGL backend: only anisotropic filtering looks at the smaller mip levels.
            MipFilter = filter == Filter.Anisotropic ? MTLSamplerMipFilter.Linear : MTLSamplerMipFilter.NotMipmapped,
            MaxAnisotropy = filter == Filter.Anisotropic ? 16ul : 1ul,
            CompareFunction = comparison.ToMetal()
        };

        sampler = Native.NewSamplerState(descriptor);
        _samplers.Add(key, sampler);
        return sampler;
    }

    internal void UploadTexture(MTLTexture texture, ReadOnlySpan<byte> pixels, int firstRow, int width, int height,
        bool generateMipMaps)
    {
        using var pool = ObjC.Pool();

        var source = Upload(pixels);
        var encoder = Commands().BlitCommandEncoder();

        encoder.CopyFromBuffer(((MetalBuffer)source.Buffer).Native, (ulong)source.Offset,
            (ulong)(pixels.Length / height), (ulong)pixels.Length, Size(width, height), texture, 0, 0,
            new MTLOrigin { y = (ulong)firstRow });

        if (generateMipMaps)
        {
            encoder.GenerateMipmaps(texture);
        }

        encoder.EndEncoding();
    }

    public override BackingBuffer CopyToBuffer(ExplicitTextureView view, out int size)
    {
        using var pool = ObjC.Pool();

        var source = (MetalTextureView)view;
        source.ThrowIfDisposed();
        FinishPasses();

        var stride = source.Width * TextureFormats.BytesPerPixel(source.Format);
        size = stride * source.Height;
        var target = (MetalBuffer)RentBuffer(size);

        var encoder = Commands().BlitCommandEncoder();
        encoder.CopyFromTexture(source.Native, 0, 0, default(MTLOrigin), Size(source.Width, source.Height),
            target.Native, 0, (ulong)stride, (ulong)(stride * source.Height));
        encoder.EndEncoding();
        return target;
    }

    private static MTLSize Size(int width, int height)
    {
        return new MTLSize { width = (ulong)width, height = (ulong)height, depth = 1 };
    }

    #endregion

    #region Drawing

    protected override void BeginPass(in PassDescription pass)
    {
        using var pool = ObjC.Pool();
        using var descriptor = new MTLRenderPassDescriptor();

        for (var i = 0; i < pass.Colors.Length; i++)
        {
            var attachment = descriptor.ColorAttachments.Object((ulong)i);
            var view = (MetalTextureView)pass.Colors[i];
            attachment.Texture = view.Drawn;
            attachment.StoreAction = MTLStoreAction.Unknown; // Said at the end, see EndPass.
            if (view.Samples > 1)
            {
                attachment.ResolveTexture = view.Native;
            }

            if (pass.ColorClears[i] is { } color)
            {
                attachment.LoadAction = MTLLoadAction.Clear;
                attachment.ClearColor = new MTLClearColor
                {
                    red = color.Red, green = color.Green, blue = color.Blue, alpha = color.Alpha
                };
            }
            else
            {
                attachment.LoadAction = MTLLoadAction.Load;
            }
        }

        _hasDepth = pass.Depth != null;
        _passColors = pass.Colors;
        _passDepth = pass.Depth;

        if (pass.Depth is MetalTextureView depth)
        {
            var load = pass.DepthClear == null ? MTLLoadAction.Load : MTLLoadAction.Clear;

            var attachment = descriptor.DepthAttachment;
            attachment.Texture = depth.Drawn;
            attachment.LoadAction = load;
            attachment.StoreAction = MTLStoreAction.Unknown;
            attachment.ClearDepth = pass.DepthClear?.Depth ?? 1.0;

            if (TextureFormats.HasStencil(depth.Format))
            {
                var stencil = descriptor.StencilAttachment;
                stencil.Texture = depth.Drawn;
                stencil.LoadAction = load;
                stencil.StoreAction = MTLStoreAction.Unknown;
                stencil.ClearStencil = pass.DepthClear?.Stencil ?? 0;
            }
        }

        _encoder = Commands().RenderCommandEncoder(descriptor);
        ObjC.Retain(_encoder.NativePtr);

        // The contract's front faces run counter-clockwise; Metal's default is the opposite.
        _encoder.SetFrontFacingWinding(MTLWinding.CounterClockwise);

        _boundPipeline = 0;
        _boundRasterizer = null;
        _boundDepthState = default;
    }

    protected override void EndPass()
    {
        for (var i = 0; i < _passColors.Length; i++)
        {
            var isKept = !IsForgotten(_passColors[i]);
            _encoder.SetColorStoreAction(_passColors[i].Samples > 1 ? isKept ? MTLStoreAction.StoreAndMultisampleResolve : MTLStoreAction.MultisampleResolve
                : isKept ? MTLStoreAction.Store : MTLStoreAction.DontCare, (ulong)i);
        }

        if (_passDepth != null)
        {
            var action = IsForgotten(_passDepth) ? MTLStoreAction.DontCare : MTLStoreAction.Store;
            _encoder.SetDepthStoreAction(action);
            if (TextureFormats.HasStencil(_passDepth.Format))
            {
                _encoder.SetStencilStoreAction(action);
            }
        }

        _encoder.EndEncoding();
        ObjC.Release(_encoder.NativePtr);
        _encoder = default;
    }

    protected override void BindState(DrawState state, ulong pipeline)
    {
        if (pipeline != _boundPipeline)
        {
            _boundPipeline = pipeline;
            _encoder.SetRenderPipelineState(new MTLRenderPipelineState((nint)pipeline));
        }

        if (!ReferenceEquals(state.Rasterizer, _boundRasterizer))
        {
            _boundRasterizer = state.Rasterizer;
            _encoder.SetCullMode(state.Rasterizer.CullMode.ToMetal());
            _encoder.SetTriangleFillMode(state.Rasterizer.FillMode == FillMode.Wireframe
                ? MTLTriangleFillMode.Lines
                : MTLTriangleFillMode.Fill);
            _encoder.SetDepthClipMode(state.Rasterizer.IsDepthClipEnabled
                ? MTLDepthClipMode.Clip
                : MTLDepthClipMode.Clamp);

            var bias = state.Rasterizer.IsPolygonOffsetEnabled ? 1f : 0f;
            _encoder.SetDepthBias(bias, bias, 0f);
        }

        if (_hasDepth)
        {
            var depthState = DepthState(state.DepthStencil);
            if (depthState.NativePtr != _boundDepthState.NativePtr)
            {
                _boundDepthState = depthState;
                _encoder.SetDepthStencilState(depthState);
            }
        }

        var viewport = state.EffectiveViewport;
        _encoder.SetViewport(new MTLViewport
        {
            originX = viewport.X, originY = viewport.Y, width = viewport.Width, height = viewport.Height,
            znear = 0, zfar = 1
        });

        var scissor = state.EffectiveScissor;
        _encoder.SetScissorRect(new MTLScissorRect
        {
            x = (ulong)scissor.X, y = (ulong)scissor.Y, width = (ulong)scissor.Width, height = (ulong)scissor.Height
        });

        if (state.Layout.Elements.Count > 0)
        {
            _encoder.SetVertexBuffer(((MetalBuffer)state.VertexBuffer.Backing).Native, 0, VertexBufferIndex);
        }

        if (state.BindingsChanged)
        {
            BindResources(state);
        }
    }

    private void BindResources(DrawState state)
    {
        foreach (var binding in state.Pipeline.Bindings)
        {
            if (binding.Kind == BindingKind.Texture)
            {
                var view = (MetalTextureView)state.Textures[binding.Slot];
                var sampler = state.Samplers[binding.Slot] is MetalSampler own ? own.Native : view.Sampler;
                var slot = (ulong)binding.Slot;

                _encoder.SetVertexTexture(view.Native, slot);
                _encoder.SetFragmentTexture(view.Native, slot);
                _encoder.SetVertexSamplerState(sampler, slot);
                _encoder.SetFragmentSamplerState(sampler, slot);
                continue;
            }

            var slice = binding.Kind == BindingKind.ConstantBuffer
                ? ((ExplicitConstantBuffer)state.ConstantBuffers[binding.Slot]).Resolve()
                : state.StructuredBuffer(binding.Slot);

            var buffer = ((MetalBuffer)slice.Buffer).Native;
            _encoder.SetVertexBuffer(buffer, (ulong)slice.Offset, (ulong)binding.Binding);
            _encoder.SetFragmentBuffer(buffer, (ulong)slice.Offset, (ulong)binding.Binding);
        }
    }

    private MTLDepthStencilState DepthState(DepthStencilState state)
    {
        if (_depthStates.TryGetValue(state, out var native))
        {
            return native;
        }

        // Metal has no switch for the depth test: "off" is a comparison that always passes. In OpenGL and
        // Direct3D switching the test off also stops depth writes, so that is reproduced here.
        using var descriptor = new MTLDepthStencilDescriptor
        {
            DepthCompareFunction = state.IsDepthTestEnabled
                ? state.DepthComparison.ToMetal()
                : MTLCompareFunction.Always,
            DepthWriteEnabled = state.IsDepthTestEnabled && state.IsDepthWriteEnabled
        };

        native = Native.NewDepthStencilState(descriptor);
        _depthStates.Add(state, native);
        return native;
    }

    protected override void Draw(PrimitiveTopology topology, int vertexCount, int instanceCount)
    {
        _encoder.DrawPrimitives(topology.ToMetal(), 0, (ulong)vertexCount, (ulong)instanceCount);
    }

    protected override void DrawIndexed(PrimitiveTopology topology, BackingBuffer indices, bool is16Bit,
        int indexCount, int firstIndex, int vertexOffset)
    {
        var indexSize = is16Bit ? sizeof(ushort) : sizeof(uint);

        _encoder.DrawIndexedPrimitives(topology.ToMetal(), (ulong)indexCount,
            is16Bit ? MTLIndexType.UInt16 : MTLIndexType.UInt32, ((MetalBuffer)indices).Native,
            (ulong)(firstIndex * (long)indexSize), 1, vertexOffset, 0);
    }

    #endregion
}
