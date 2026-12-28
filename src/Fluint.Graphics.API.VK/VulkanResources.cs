//
// VulkanResources.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Silk.NET.Vulkan;
using Filter = Fluint.Layer.Graphics.API.Filter;
using Format = Fluint.Layer.Graphics.API.Format;
using PrimitiveTopology = Fluint.Layer.Graphics.API.PrimitiveTopology;
using VkBuffer = Silk.NET.Vulkan.Buffer;
using VkFormat = Silk.NET.Vulkan.Format;
using VkPolygonMode = Silk.NET.Vulkan.PolygonMode;
using Viewport = Fluint.Layer.Mathematics.Viewport;

namespace Fluint.Graphics.API.VK;

internal sealed unsafe class VulkanBuffer : BackingBuffer
{
    private readonly VulkanDevice _device;
    private readonly DeviceMemory _memory;

    public VulkanBuffer(VulkanDevice device, int capacity) : base(capacity)
    {
        _device = device;

        // Backing buffers are passed from user to user, so each is allowed to be anything.
        var info = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo,
            Size = (ulong)capacity,
            Usage = BufferUsageFlags.VertexBufferBit | BufferUsageFlags.IndexBufferBit |
                    BufferUsageFlags.UniformBufferBit | BufferUsageFlags.StorageBufferBit |
                    BufferUsageFlags.TransferSrcBit | BufferUsageFlags.TransferDstBit,
            SharingMode = SharingMode.Exclusive
        };

        VkBuffer buffer;
        device.Api.CreateBuffer(device.Handle, &info, null, &buffer).Check("creating a buffer");
        Handle = buffer;

        MemoryRequirements requirements;
        device.Api.GetBufferMemoryRequirements(device.Handle, buffer, &requirements);

        // Best is memory on the GPU that the CPU can also write; every GPU has at least the second kind.
        _memory = device.Allocate(in requirements,
            MemoryPropertyFlags.DeviceLocalBit | MemoryPropertyFlags.HostVisibleBit |
            MemoryPropertyFlags.HostCoherentBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);

        device.Api.BindBufferMemory(device.Handle, buffer, _memory, 0).Check("giving a buffer its memory");

        void* mapped;
        device.Api.MapMemory(device.Handle, _memory, 0, Vk.WholeSize, 0, &mapped).Check("mapping a buffer");
        Mapped = (nint)mapped;
    }

    public VkBuffer Handle
    {
        get;
    }

    public override void Destroy()
    {
        _device.Api.DestroyBuffer(_device.Handle, Handle, null);
        _device.Api.FreeMemory(_device.Handle, _memory, null);
    }
}

/// <summary>
///     An image together with the layout it is in at this point of the command stream.
/// </summary>
internal sealed unsafe class VulkanImage
{
    public VulkanImage(VulkanDevice device, Image handle, VkFormat format, ImageAspectFlags aspect, int mipLevels)
    {
        Handle = handle;
        Format = format;
        Aspect = aspect;
        MipLevels = mipLevels;

        var info = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = handle,
            ViewType = ImageViewType.Type2D,
            Format = format,
            SubresourceRange = new ImageSubresourceRange(aspect, 0, (uint)mipLevels, 0, 1)
        };

        ImageView view;
        device.Api.CreateImageView(device.Handle, &info, null, &view).Check("creating an image view");
        View = view;
    }

    public Image Handle
    {
        get;
    }

    public ImageView View
    {
        get;
    }

    public VkFormat Format
    {
        get;
    }

    public ImageAspectFlags Aspect
    {
        get;
    }

    public int MipLevels
    {
        get;
    }

    public ImageLayout Layout
    {
        get;
        set;
    } = ImageLayout.Undefined;
}

internal sealed class VulkanTextureView : ExplicitTextureView
{
    public VulkanTextureView(VulkanDevice device, GraphicsResource owner, VulkanImage image, TextureViewType type,
        int width, int height, Format format, Sampler sampler, int samples = 1, VulkanImage drawn = null)
        : base(device, owner, type, width, height, format, (uint)image.Format, samples)
    {
        Image = image;
        Drawn = drawn ?? image;
        Sampler = sampler;
    }

    public VulkanImage Image
    {
        get;
    }

    /// <summary>
    ///     What a pass draws into: the image itself, or the one with several samples for every pixel.
    /// </summary>
    public VulkanImage Drawn
    {
        get;
    }

    /// <summary>
    ///     How the texture is read when the command list sets no sampler.
    /// </summary>
    public Sampler Sampler
    {
        get;
    }
}

internal sealed unsafe class VulkanTexture : GraphicsResource, ITexture, IDepthBuffer
{
    private readonly TextureDescription _description;
    private readonly VulkanDevice _device;
    private readonly Image _handle;
    private readonly VulkanImage _image;
    private readonly DeviceMemory _memory;
    private readonly Image _samplesHandle;
    private readonly VulkanImage _samples;
    private readonly DeviceMemory _samplesMemory;
    private readonly VulkanTextureView _view;

    public VulkanTexture(VulkanDevice device, in TextureDescription description) : base(device)
    {
        _device = device;
        _description = description;

        try
        {
            description.Validate();
            var format = device.NativeFormat(description.Format);

            var usage = ImageUsageFlags.None;
            var aspect = ImageAspectFlags.ColorBit;

            if (TextureFormats.IsDepth(description.Format))
            {
                usage |= ImageUsageFlags.DepthStencilAttachmentBit;
                aspect = ImageAspectFlags.DepthBit;
                if (TextureFormats.HasStencil(description.Format))
                {
                    aspect |= ImageAspectFlags.StencilBit;
                }
            }
            else
            {
                usage |= ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit;
            }

            if (description.Usage.HasFlag(TextureViewType.RenderTarget))
            {
                usage |= ImageUsageFlags.ColorAttachmentBit;
            }

            if (description.Usage.HasFlag(TextureViewType.ShaderResource))
            {
                usage |= ImageUsageFlags.SampledBit;
            }

            var info = new ImageCreateInfo
            {
                SType = StructureType.ImageCreateInfo,
                ImageType = ImageType.Type2D,
                Format = format,
                Extent = new Extent3D((uint)description.Width, (uint)description.Height, 1),
                MipLevels = (uint)description.MipLevels,
                ArrayLayers = 1,
                Samples = SampleCountFlags.Count1Bit,
                Tiling = ImageTiling.Optimal,
                Usage = usage,
                SharingMode = SharingMode.Exclusive,
                InitialLayout = ImageLayout.Undefined
            };

            // Nobody reads a depth buffer, so with several samples there is no other image for their average.
            var hasDepth = TextureFormats.IsDepth(description.Format);
            info.Samples = hasDepth ? (SampleCountFlags)description.Samples : SampleCountFlags.Count1Bit;
            (_handle, _memory) = Create(device, info);
            _image = new VulkanImage(device, _handle, format, aspect, description.MipLevels);
            if (description.Samples > 1 && !hasDepth)
            {
                info.Samples = (SampleCountFlags)description.Samples;
                info.Usage = ImageUsageFlags.ColorAttachmentBit;
                (_samplesHandle, _samplesMemory) = Create(device, info);
                _samples = new VulkanImage(device, _samplesHandle, format, aspect, 1);
            }

            _view = new VulkanTextureView(device, this, _image, description.Usage, description.Width,
                description.Height, description.Format,
                device.Sampler(description.AddressMode, description.AddressMode, description.Filter,
                    ComparisonFunction.Never), description.Samples, _samples);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static (Image, DeviceMemory) Create(VulkanDevice device, ImageCreateInfo info)
    {
        Image image;
        device.Api.CreateImage(device.Handle, &info, null, &image).Check("creating a texture");
        MemoryRequirements requirements;
        device.Api.GetImageMemoryRequirements(device.Handle, image, &requirements);
        var memory = device.Allocate(in requirements, MemoryPropertyFlags.DeviceLocalBit, MemoryPropertyFlags.None);
        device.Api.BindImageMemory(device.Handle, image, memory, 0).Check("giving a texture its memory");
        return (image, memory);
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
        _device.UploadTexture(_image, bytes[..size], 0, Width, Height);
    }

    public void SetRows<T>(T[] data, int first, int count) where T : unmanaged
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);
        var bytes = MemoryMarshal.AsBytes<T>(data);
        var (from, size) = _description.CheckRows(bytes.Length, first, count);
        _device.UploadTexture(_image, bytes.Slice(from, size), first, Width, count);
    }

    protected override void Release()
    {
        if (_view != null)
        {
            _device.ForgetView(_view);
        }

        _device.Retire(() =>
        {
            // Destroying a null handle does nothing, so a half-built texture needs no special treatment.
            _device.Api.DestroyImageView(_device.Handle, _image?.View ?? default, null);
            _device.Api.DestroyImage(_device.Handle, _handle, null);
            _device.Api.FreeMemory(_device.Handle, _memory, null);
            _device.Api.DestroyImageView(_device.Handle, _samples?.View ?? default, null);
            _device.Api.DestroyImage(_device.Handle, _samplesHandle, null);
            _device.Api.FreeMemory(_device.Handle, _samplesMemory, null);
        });
    }
}

internal sealed class VulkanSampler : GraphicsResource, ISampler
{
    public VulkanSampler(VulkanDevice device, TextureAddressMode addressModeU, TextureAddressMode addressModeV,
        Filter filter, ComparisonFunction comparisonFunction) : base(device)
    {
        AddressModeU = addressModeU;
        AddressModeV = addressModeV;
        Filter = filter;
        ComparisonFunction = comparisonFunction;
        Native = device.Sampler(addressModeU, addressModeV, filter, comparisonFunction);
    }

    public Sampler Native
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

internal sealed unsafe class VulkanShader : ExplicitShader
{
    private readonly VulkanDevice _device;
    private ModuleObject _module;

    public VulkanShader(VulkanDevice device) : base(device)
    {
        _device = device;
    }

    public ShaderModule Module => _module.Native;

    public override void Dispose()
    {
        _module?.Dispose();
        InputLayout?.Dispose();
    }

    protected override void CreateModule(ShaderStage stage)
    {
        fixed (byte* code = Compiled.SpirV)
        {
            var info = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)Compiled.SpirV.Length,
                PCode = (uint*)code
            };

            ShaderModule module;
            _device.Api.CreateShaderModule(_device.Handle, &info, null, &module).Check($"loading {Name}");
            _module = new ModuleObject(_device, module);
        }
    }

    private sealed class ModuleObject : GraphicsResource
    {
        public ModuleObject(VulkanDevice device, ShaderModule native) : base(device)
        {
            Native = native;
        }

        public ShaderModule Native
        {
            get;
        }

        protected override void Release()
        {
            // Only needed to build pipelines, so the GPU never looks at it.
            var device = (VulkanDevice)Device;
            device.Api.DestroyShaderModule(device.Handle, Native, null);
        }
    }
}

internal sealed unsafe class VulkanPipeline : ExplicitPipeline
{
    private readonly VulkanDevice _device;
    private readonly string _name;
    private readonly VulkanShader _pixelShader;
    private readonly VulkanShader _vertexShader;

    public VulkanPipeline(VulkanDevice device, VulkanShader vertexShader, VulkanShader pixelShader,
        IInputLayout inputLayout, IBlendState blendState, IDepthStencilState depthStencilState,
        IRasterizerState rasterizerState, Viewport viewport, PrimitiveTopology primitiveTopology)
        : base(device, vertexShader, pixelShader, inputLayout, blendState, depthStencilState, rasterizerState,
            viewport, primitiveTopology)
    {
        _device = device;
        _vertexShader = vertexShader;
        _pixelShader = pixelShader;
        _name = $"{vertexShader.Name} + {pixelShader.Name}";

        // The set layout says which kinds of resources the shaders expect and under which numbers.
        var bindings = stackalloc DescriptorSetLayoutBinding[Bindings.Count];
        for (var i = 0; i < Bindings.Count; i++)
        {
            bindings[i] = new DescriptorSetLayoutBinding
            {
                Binding = (uint)Bindings[i].Binding,
                DescriptorType = DescriptorTypeOf(Bindings[i].Kind),
                DescriptorCount = 1,
                StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit
            };
        }

        var setInfo = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = (uint)Bindings.Count,
            PBindings = bindings
        };

        DescriptorSetLayout setLayout;
        device.Api.CreateDescriptorSetLayout(device.Handle, &setInfo, null, &setLayout)
            .Check("describing shader resources");
        SetLayout = setLayout;

        var layoutInfo = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &setLayout
        };

        PipelineLayout layout;
        device.Api.CreatePipelineLayout(device.Handle, &layoutInfo, null, &layout)
            .Check("describing shader resources");
        PipelineLayout = layout;
        Needs = (1, Bindings.Count(binding => binding.Kind == BindingKind.ConstantBuffer), Bindings.Count(binding => binding.Kind == BindingKind.StructuredBuffer),
            Bindings.Count(binding => binding.Kind is not (BindingKind.ConstantBuffer or BindingKind.StructuredBuffer)));
    }

    public DescriptorSetLayout SetLayout
    {
        get;
    }

    public PipelineLayout PipelineLayout
    {
        get;
    }

    /// <summary>What a set for it takes out of a pool: itself, and constants, buffers and images.</summary>
    public (int Sets, int Constants, int Buffers, int Images) Needs
    {
        get;
    }

    public static DescriptorType DescriptorTypeOf(BindingKind kind)
    {
        return kind switch
        {
            BindingKind.ConstantBuffer => DescriptorType.UniformBuffer,
            BindingKind.StructuredBuffer => DescriptorType.StorageBuffer,
            _ => DescriptorType.CombinedImageSampler
        };
    }

    protected override ulong CreateVariant(in PipelineKey key)
    {
        fixed (byte* entry = "main\0"u8)
        {
            var stages = stackalloc PipelineShaderStageCreateInfo[2];
            stages[0] = new PipelineShaderStageCreateInfo
            {
                SType = StructureType.PipelineShaderStageCreateInfo,
                Stage = ShaderStageFlags.VertexBit,
                Module = _vertexShader.Module,
                PName = entry
            };
            stages[1] = new PipelineShaderStageCreateInfo
            {
                SType = StructureType.PipelineShaderStageCreateInfo,
                Stage = ShaderStageFlags.FragmentBit,
                Module = _pixelShader.Module,
                PName = entry
            };

            var elements = key.Layout.Elements;
            var attributes = stackalloc VertexInputAttributeDescription[elements.Count];
            for (var i = 0; i < elements.Count; i++)
            {
                attributes[i] = new VertexInputAttributeDescription((uint)elements[i].Location, 0,
                    elements[i].Format.ToVulkanVertex(), (uint)elements[i].Offset);
            }

            var vertexBuffer = new VertexInputBindingDescription(0, (uint)key.VertexStride, VertexInputRate.Vertex);
            var vertexInput = new PipelineVertexInputStateCreateInfo
            {
                SType = StructureType.PipelineVertexInputStateCreateInfo,
                VertexBindingDescriptionCount = elements.Count > 0 ? 1u : 0u,
                PVertexBindingDescriptions = &vertexBuffer,
                VertexAttributeDescriptionCount = (uint)elements.Count,
                PVertexAttributeDescriptions = attributes
            };

            var assembly = new PipelineInputAssemblyStateCreateInfo
            {
                SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = key.Topology.ToVulkan()
            };

            // The rectangles themselves are set per draw; see the dynamic states below.
            var viewports = new PipelineViewportStateCreateInfo
            {
                SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1
            };

            var bias = key.Rasterizer.IsPolygonOffsetEnabled ? 1f : 0f;
            var rasterization = new PipelineRasterizationStateCreateInfo
            {
                SType = StructureType.PipelineRasterizationStateCreateInfo,
                DepthClampEnable = !key.Rasterizer.IsDepthClipEnabled && _device.SupportsDepthClamp,
                PolygonMode = key.Rasterizer.FillMode == FillMode.Wireframe && _device.SupportsWireframe
                    ? VkPolygonMode.Line
                    : VkPolygonMode.Fill,
                CullMode = key.Rasterizer.CullMode.ToVulkan(),
                FrontFace = FrontFace.CounterClockwise,
                DepthBiasEnable = key.Rasterizer.IsPolygonOffsetEnabled,
                DepthBiasConstantFactor = bias,
                DepthBiasSlopeFactor = bias,
                LineWidth = 1f
            };

            var multisample = new PipelineMultisampleStateCreateInfo
            {
                SType = StructureType.PipelineMultisampleStateCreateInfo,
                RasterizationSamples = (SampleCountFlags)key.Samples
            };

            var depthStencil = new PipelineDepthStencilStateCreateInfo
            {
                SType = StructureType.PipelineDepthStencilStateCreateInfo,
                DepthTestEnable = key.DepthStencil.IsDepthTestEnabled,
                DepthWriteEnable = key.DepthStencil.IsDepthTestEnabled && key.DepthStencil.IsDepthWriteEnabled,
                DepthCompareOp = key.DepthStencil.DepthComparison.ToVulkan(),
                MaxDepthBounds = 1f
            };

            var targets = stackalloc PipelineColorBlendAttachmentState[ExplicitDevice.MaxColorTargets];
            var formats = stackalloc VkFormat[ExplicitDevice.MaxColorTargets];
            for (var i = 0; i < key.ColorCount; i++)
            {
                formats[i] = (VkFormat)key.ColorFormat(i);
                targets[i] = new PipelineColorBlendAttachmentState
                {
                    BlendEnable = key.Blend.IsBlendEnabled,
                    SrcColorBlendFactor = key.Blend.SourceBlend.ToVulkan(),
                    DstColorBlendFactor = key.Blend.DestinationBlend.ToVulkan(),
                    ColorBlendOp = key.Blend.BlendOperation.ToVulkan(),
                    SrcAlphaBlendFactor = key.Blend.SourceAlphaBlend.ToVulkan(),
                    DstAlphaBlendFactor = key.Blend.DestinationAlphaBlend.ToVulkan(),
                    AlphaBlendOp = key.Blend.BlendOperationAlpha.ToVulkan(),
                    ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit |
                                     ColorComponentFlags.ABit
                };
            }

            var blend = new PipelineColorBlendStateCreateInfo
            {
                SType = StructureType.PipelineColorBlendStateCreateInfo,
                AttachmentCount = (uint)key.ColorCount,
                PAttachments = targets
            };

            var dynamicStates = stackalloc DynamicState[2] { DynamicState.Viewport, DynamicState.Scissor };
            var dynamic = new PipelineDynamicStateCreateInfo
            {
                SType = StructureType.PipelineDynamicStateCreateInfo,
                DynamicStateCount = 2,
                PDynamicStates = dynamicStates
            };

            var depthFormat = (VkFormat)key.DepthFormat;
            var rendering = new PipelineRenderingCreateInfo
            {
                SType = StructureType.PipelineRenderingCreateInfo,
                ColorAttachmentCount = (uint)key.ColorCount,
                PColorAttachmentFormats = formats,
                DepthAttachmentFormat = depthFormat,
                StencilAttachmentFormat = depthFormat is VkFormat.D24UnormS8Uint or VkFormat.D32SfloatS8Uint
                    ? depthFormat
                    : VkFormat.Undefined
            };

            var info = new GraphicsPipelineCreateInfo
            {
                SType = StructureType.GraphicsPipelineCreateInfo,
                PNext = &rendering,
                StageCount = 2,
                PStages = stages,
                PVertexInputState = &vertexInput,
                PInputAssemblyState = &assembly,
                PViewportState = &viewports,
                PRasterizationState = &rasterization,
                PMultisampleState = &multisample,
                PDepthStencilState = &depthStencil,
                PColorBlendState = &blend,
                PDynamicState = &dynamic,
                Layout = PipelineLayout
            };

            Pipeline pipeline;
            _device.Api.CreateGraphicsPipelines(_device.Handle, default, 1, &info, null, &pipeline)
                .Check($"building the pipeline {_name}");
            return pipeline.Handle;
        }
    }

    protected override void DestroyVariant(ulong variant)
    {
        _device.Api.DestroyPipeline(_device.Handle, new Pipeline(variant), null);
    }

    protected override void Release()
    {
        base.Release();

        // The base constructor may have failed before the fields were set, and then there is nothing to delete.
        _device?.Retire(() =>
        {
            _device.Api.DestroyPipelineLayout(_device.Handle, PipelineLayout, null);
            _device.Api.DestroyDescriptorSetLayout(_device.Handle, SetLayout, null);
        });
    }
}
