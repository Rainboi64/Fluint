//
// VulkanDevice.Drawing.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Silk.NET.Vulkan;
using Filter = Fluint.Layer.Graphics.API.Filter;
using Format = Fluint.Layer.Graphics.API.Format;
using PrimitiveTopology = Fluint.Layer.Graphics.API.PrimitiveTopology;
using VkBuffer = Silk.NET.Vulkan.Buffer;
using VkFilter = Silk.NET.Vulkan.Filter;
using VkFormat = Silk.NET.Vulkan.Format;
using VkViewport = Silk.NET.Vulkan.Viewport;

namespace Fluint.Graphics.API.VK;

public sealed unsafe partial class VulkanDevice
{
    // How many bindings one descriptor pool has room for.
    private const int SetsPerPool = 512, ConstantsPerPool = SetsPerPool * 3, BuffersPerPool = SetsPerPool * 3, ImagesPerPool = SetsPerPool * 6;

    private readonly record struct SamplerKey(
        TextureAddressMode U,
        TextureAddressMode V,
        Filter Filter,
        ComparisonFunction Comparison);

    private readonly Dictionary<SamplerKey, Sampler> _samplers = [];
    private ulong _boundPipeline;

    internal bool SupportsWireframe => _supportsWireframe;

    internal bool SupportsDepthClamp => _supportsDepthClamp;

    #region Memory

    /// <summary>
    ///     Allocates memory that fits <paramref name="requirements" /> and has the first obtainable of the given
    ///     sets of properties.
    /// </summary>
    internal DeviceMemory Allocate(in MemoryRequirements requirements, params ReadOnlySpan<MemoryPropertyFlags> wanted)
    {
        foreach (var properties in wanted)
        {
            for (var type = 0; type < _memory.MemoryTypeCount; type++)
            {
                if ((requirements.MemoryTypeBits & (1u << type)) == 0 ||
                    !_memory.MemoryTypes[type].PropertyFlags.HasFlag(properties))
                {
                    continue;
                }

                var info = new MemoryAllocateInfo
                {
                    SType = StructureType.MemoryAllocateInfo,
                    AllocationSize = requirements.Size,
                    MemoryTypeIndex = (uint)type
                };

                DeviceMemory memory;
                if (_vk.AllocateMemory(_device, &info, null, &memory) == Result.Success)
                {
                    return memory;
                }
            }
        }

        throw new EngineApiException(BackendName, $"could not allocate {requirements.Size} bytes of GPU memory");
    }

    protected override BackingBuffer CreateBackingBuffer(int capacity)
    {
        return new VulkanBuffer(this, capacity);
    }

    public override ITexture CreateTexture(in TextureDescription description)
    {
        return new VulkanTexture(this, description);
    }

    public override IDepthBuffer CreateDepthBuffer(int width, int height, Format format, int samples = 1)
    {
        if (!TextureFormats.IsDepth(format))
        {
            throw new ArgumentException($"{format} is not a depth format.", nameof(format));
        }

        return new VulkanTexture(this, new TextureDescription(width, height, format, Filter.Nearest,
            TextureAddressMode.Clamp, false, TextureViewType.DepthStencil, samples));
    }

    internal VkFormat NativeFormat(Format format)
    {
        return format == Format.D24UnormS8UInt ? _depthStencilFormat : format.ToVulkan();
    }

    /// <summary>
    ///     Sampler objects are few and drivers limit their number, so they are made once and shared.
    /// </summary>
    internal Sampler Sampler(TextureAddressMode addressModeU, TextureAddressMode addressModeV, Filter filter,
        ComparisonFunction comparison)
    {
        var key = new SamplerKey(addressModeU, addressModeV, filter, comparison);
        if (_samplers.TryGetValue(key, out var sampler))
        {
            return sampler;
        }

        var minMag = filter is Filter.Linear or Filter.Anisotropic ? VkFilter.Linear : VkFilter.Nearest;
        var useMipMaps = filter == Filter.Anisotropic;

        PhysicalDeviceProperties properties;
        _vk.GetPhysicalDeviceProperties(_physicalDevice, &properties);

        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MinFilter = minMag,
            MagFilter = minMag,
            MipmapMode = useMipMaps ? SamplerMipmapMode.Linear : SamplerMipmapMode.Nearest,
            AddressModeU = addressModeU.ToVulkan(),
            AddressModeV = addressModeV.ToVulkan(),
            AddressModeW = SamplerAddressMode.ClampToEdge,

            // Matches the OpenGL backend: only anisotropic filtering looks at the smaller mip levels.
            MaxLod = useMipMaps ? Vk.LodClampNone : 0f,
            AnisotropyEnable = useMipMaps && _supportsAnisotropy,
            MaxAnisotropy = Math.Min(16f, properties.Limits.MaxSamplerAnisotropy),
            CompareEnable = comparison != ComparisonFunction.Never,
            CompareOp = comparison.ToVulkan(),
            BorderColor = BorderColor.FloatTransparentBlack
        };

        _vk.CreateSampler(_device, &info, null, &sampler).Check("creating a sampler");
        _samplers.Add(key, sampler);
        return sampler;
    }

    #endregion

    #region Images

    /// <summary>
    ///     Prepares an image for a different use. The GPU stores an image differently depending on whether it is
    ///     drawn into, sampled or copied (its "layout"), and it works on many commands at once, so it has to be told
    ///     both that the layout changes and that everything before this point must be finished first. Vulkan calls
    ///     that a barrier.
    ///     <para>
    ///         The barrier is the broadest there is: all work before it, all work after it. A finer one would let the
    ///         GPU overlap more, which matters with dozens of passes per frame and not with a handful.
    ///     </para>
    /// </summary>
    private void Transition(VulkanImage image, ImageLayout layout)
    {
        Barrier(image, image.Layout, layout, 0, image.MipLevels);
        image.Layout = layout;
    }

    private void Barrier(VulkanImage image, ImageLayout from, ImageLayout to, int firstLevel, int levelCount)
    {
        var barrier = new ImageMemoryBarrier2
        {
            SType = StructureType.ImageMemoryBarrier2,
            SrcStageMask = PipelineStageFlags2.AllCommandsBit,
            SrcAccessMask = AccessFlags2.MemoryWriteBit,
            DstStageMask = PipelineStageFlags2.AllCommandsBit,
            DstAccessMask = AccessFlags2.MemoryReadBit | AccessFlags2.MemoryWriteBit,
            OldLayout = from,
            NewLayout = to,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image.Handle,
            SubresourceRange = new ImageSubresourceRange(image.Aspect, (uint)firstLevel, (uint)levelCount, 0, 1)
        };

        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo, ImageMemoryBarrierCount = 1, PImageMemoryBarriers = &barrier
        };

        _vk.CmdPipelineBarrier2(Commands(), &dependency);
    }

    internal void UploadTexture(VulkanImage image, ReadOnlySpan<byte> pixels, int firstRow, int width, int height)
    {
        var source = Upload(pixels);
        Transition(image, ImageLayout.TransferDstOptimal);

        var region = new BufferImageCopy
        {
            BufferOffset = (ulong)source.Offset,
            ImageSubresource = new ImageSubresourceLayers(image.Aspect, 0, 0, 1),
            ImageOffset = new Offset3D(0, firstRow, 0),
            ImageExtent = new Extent3D((uint)width, (uint)height, 1)
        };

        _vk.CmdCopyBufferToImage(Commands(), ((VulkanBuffer)source.Buffer).Handle, image.Handle,
            ImageLayout.TransferDstOptimal, 1, &region);

        if (image.MipLevels > 1)
        {
            GenerateMipMaps(image, width, height);
        }

        Transition(image, ImageLayout.ShaderReadOnlyOptimal);
    }

    /// <summary>
    ///     Fills each level by shrinking the one before it to half size.
    /// </summary>
    private void GenerateMipMaps(VulkanImage image, int width, int height)
    {
        for (var level = 1; level < image.MipLevels; level++)
        {
            Barrier(image, ImageLayout.TransferDstOptimal, ImageLayout.TransferSrcOptimal, level - 1, 1);

            var nextWidth = Math.Max(width / 2, 1);
            var nextHeight = Math.Max(height / 2, 1);

            var blit = new ImageBlit
            {
                SrcSubresource = new ImageSubresourceLayers(image.Aspect, (uint)level - 1, 0, 1),
                DstSubresource = new ImageSubresourceLayers(image.Aspect, (uint)level, 0, 1)
            };
            blit.SrcOffsets[1] = new Offset3D(width, height, 1);
            blit.DstOffsets[1] = new Offset3D(nextWidth, nextHeight, 1);

            _vk.CmdBlitImage(Commands(), image.Handle, ImageLayout.TransferSrcOptimal, image.Handle,
                ImageLayout.TransferDstOptimal, 1, &blit, VkFilter.Linear);

            width = nextWidth;
            height = nextHeight;
        }

        // Bring all levels back to one layout, so the image can be tracked as a whole again.
        Barrier(image, ImageLayout.TransferSrcOptimal, ImageLayout.TransferDstOptimal, 0, image.MipLevels - 1);
    }

    public override byte[] ReadTexture(TextureView view)
    {
        var source = (VulkanTextureView)view;
        source.ThrowIfDisposed();
        FinishPasses();

        var size = source.Width * source.Height * TextureFormats.BytesPerPixel(source.Format);
        var target = (VulkanBuffer)RentBuffer(size);

        Transition(source.Image, ImageLayout.TransferSrcOptimal);

        var region = new BufferImageCopy
        {
            ImageSubresource = new ImageSubresourceLayers(source.Image.Aspect, 0, 0, 1),
            ImageExtent = new Extent3D((uint)source.Width, (uint)source.Height, 1)
        };

        _vk.CmdCopyImageToBuffer(Commands(), source.Image.Handle, ImageLayout.TransferSrcOptimal, target.Handle, 1,
            &region);

        // Makes the copied bytes visible to the CPU, not just to later GPU work.
        var barrier = new MemoryBarrier2
        {
            SType = StructureType.MemoryBarrier2,
            SrcStageMask = PipelineStageFlags2.AllTransferBit,
            SrcAccessMask = AccessFlags2.TransferWriteBit,
            DstStageMask = PipelineStageFlags2.HostBit,
            DstAccessMask = AccessFlags2.HostReadBit
        };
        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo, MemoryBarrierCount = 1, PMemoryBarriers = &barrier
        };
        _vk.CmdPipelineBarrier2(Commands(), &dependency);

        Flush(true);

        var pixels = new ReadOnlySpan<byte>((void*)target.Mapped, size).ToArray();
        ReturnBuffer(target);
        return pixels;
    }

    protected override bool NeedsTransitionForSampling(ExplicitTextureView view)
    {
        return ((VulkanTextureView)view).Image.Layout != ImageLayout.ShaderReadOnlyOptimal;
    }

    protected override void TransitionForSampling(ExplicitTextureView view)
    {
        Transition(((VulkanTextureView)view).Image, ImageLayout.ShaderReadOnlyOptimal);
    }

    #endregion

    #region Drawing

    protected override void BeginPass(in PassDescription pass)
    {
        var colors = stackalloc RenderingAttachmentInfo[MaxColorTargets];
        var width = int.MaxValue;
        var height = int.MaxValue;

        for (var i = 0; i < pass.Colors.Length; i++)
        {
            var view = (VulkanTextureView)pass.Colors[i];
            Transition(view.Image, ImageLayout.ColorAttachmentOptimal);
            if (view.Drawn != view.Image)
            {
                Transition(view.Drawn, ImageLayout.ColorAttachmentOptimal);
            }

            colors[i] = new RenderingAttachmentInfo
            {
                SType = StructureType.RenderingAttachmentInfo,
                ImageView = view.Drawn.View,
                ImageLayout = ImageLayout.ColorAttachmentOptimal,
                ResolveMode = view.Drawn == view.Image ? ResolveModeFlags.None : ResolveModeFlags.AverageBit,
                ResolveImageView = view.Drawn == view.Image ? default : view.Image.View,
                ResolveImageLayout = view.Drawn == view.Image ? ImageLayout.Undefined : ImageLayout.ColorAttachmentOptimal,
                LoadOp = pass.ColorClears[i] == null ? AttachmentLoadOp.Load : AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.Store
            };

            if (pass.ColorClears[i] is { } color)
            {
                colors[i].ClearValue.Color = new ClearColorValue(color.Red, color.Green, color.Blue, color.Alpha);
            }

            width = Math.Min(width, view.Width);
            height = Math.Min(height, view.Height);
        }

        var depth = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo };
        var hasStencil = false;

        if (pass.Depth is VulkanTextureView depthView)
        {
            Transition(depthView.Image, ImageLayout.DepthStencilAttachmentOptimal);

            depth.ImageView = depthView.Image.View;
            depth.ImageLayout = ImageLayout.DepthStencilAttachmentOptimal;
            depth.LoadOp = pass.DepthClear == null ? AttachmentLoadOp.Load : AttachmentLoadOp.Clear;
            depth.StoreOp = AttachmentStoreOp.Store;
            depth.ClearValue.DepthStencil = new ClearDepthStencilValue(pass.DepthClear?.Depth ?? 1f,
                pass.DepthClear?.Stencil ?? 0);

            hasStencil = depthView.Image.Aspect.HasFlag(ImageAspectFlags.StencilBit);
            width = Math.Min(width, depthView.Width);
            height = Math.Min(height, depthView.Height);
        }

        var info = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new Rect2D(new Offset2D(0, 0), new Extent2D((uint)width, (uint)height)),
            LayerCount = 1,
            ColorAttachmentCount = (uint)pass.Colors.Length,
            PColorAttachments = colors,
            PDepthAttachment = pass.Depth == null ? null : &depth,
            PStencilAttachment = hasStencil ? &depth : null
        };

        _vk.CmdBeginRendering(Commands(), &info);
        _boundPipeline = 0;
    }

    protected override void EndPass()
    {
        _vk.CmdEndRendering(Commands());
    }

    protected override void BindState(DrawState state, ulong pipeline)
    {
        var commands = Commands();

        if (pipeline != _boundPipeline)
        {
            _boundPipeline = pipeline;
            _vk.CmdBindPipeline(commands, PipelineBindPoint.Graphics, new Pipeline(pipeline));
        }

        // Vulkan's clip space has y pointing down, every other API's up. A viewport of negative height turns it
        // around, so the same matrices and shaders work everywhere.
        var area = state.EffectiveViewport;
        var viewport = new VkViewport(area.X, area.Y + area.Height, area.Width, -area.Height, 0f, 1f);
        _vk.CmdSetViewport(commands, 0, 1, &viewport);

        var clip = state.EffectiveScissor;
        var scissor = new Rect2D(new Offset2D(clip.X, clip.Y), new Extent2D((uint)clip.Width, (uint)clip.Height));
        _vk.CmdSetScissor(commands, 0, 1, &scissor);

        if (state.Layout.Elements.Count > 0)
        {
            var buffer = ((VulkanBuffer)state.VertexBuffer.Backing).Handle;
            ulong offset = 0;
            _vk.CmdBindVertexBuffers(commands, 0, 1, &buffer, &offset);
        }

        if (state.BindingsChanged && state.Pipeline.Bindings.Count > 0)
        {
            BindResources(state, commands);
        }
    }

    /// <summary>
    ///     Shaders find their resources through a descriptor set, a small table of them. A set must not change while
    ///     the GPU may still read it, so every change of resources fills a new one; whole pools of them are recycled
    ///     when their submission has finished.
    /// </summary>
    private void BindResources(DrawState state, CommandBuffer commands)
    {
        var pipeline = (VulkanPipeline)state.Pipeline;
        var set = AllocateSet(pipeline);
        var count = pipeline.Bindings.Count;

        var writes = stackalloc WriteDescriptorSet[count];
        var buffers = stackalloc DescriptorBufferInfo[count];
        var images = stackalloc DescriptorImageInfo[count];

        for (var i = 0; i < count; i++)
        {
            var binding = pipeline.Bindings[i];

            writes[i] = new WriteDescriptorSet
            {
                SType = StructureType.WriteDescriptorSet,
                DstSet = set,
                DstBinding = (uint)binding.Binding,
                DescriptorCount = 1,
                DescriptorType = VulkanPipeline.DescriptorTypeOf(binding.Kind)
            };

            if (binding.Kind == BindingKind.Texture)
            {
                var view = (VulkanTextureView)state.Textures[binding.Slot];
                var sampler = state.Samplers[binding.Slot] is VulkanSampler own ? own.Native : view.Sampler;
                images[i] = new DescriptorImageInfo(sampler, view.Image.View, ImageLayout.ShaderReadOnlyOptimal);
                writes[i].PImageInfo = &images[i];
                continue;
            }

            if (binding.Kind == BindingKind.ConstantBuffer)
            {
                var constants = (ExplicitConstantBuffer)state.ConstantBuffers[binding.Slot];
                var slice = constants.Resolve();
                buffers[i] = new DescriptorBufferInfo(((VulkanBuffer)slice.Buffer).Handle, (ulong)slice.Offset,
                    (ulong)constants.SizeInBytes);
            }
            else
            {
                buffers[i] = new DescriptorBufferInfo(
                    ((VulkanBuffer)state.StructuredBuffer(binding.Slot).Buffer).Handle, 0, Vk.WholeSize);
            }

            writes[i].PBufferInfo = &buffers[i];
        }

        _vk.UpdateDescriptorSets(_device, (uint)count, writes, 0, null);
        _vk.CmdBindDescriptorSets(commands, PipelineBindPoint.Graphics, pipeline.PipelineLayout, 0, 1, &set, 0, null);
    }

    // A driver need not say when more is taken out of a pool than it was made for. MoltenVK goes on behind its end, and shaders then read from
    // nowhere. So it is counted here.
    private DescriptorSet AllocateSet(VulkanPipeline pipeline)
    {
        var slot = _slotObjects[CurrentSlot];
        var layout = pipeline.SetLayout;
        var (_, constants, buffers, images) = pipeline.Needs;
        var taken = slot.Taken;
        if (taken.Sets >= SetsPerPool || taken.Constants + constants > ConstantsPerPool || taken.Buffers + buffers > BuffersPerPool || taken.Images + images > ImagesPerPool)
        {
            slot.DescriptorPoolIndex++;
            taken = default;
        }

        slot.Taken = (taken.Sets + 1, taken.Constants + constants, taken.Buffers + buffers, taken.Images + images);

        while (true)
        {
            var isNew = slot.DescriptorPoolIndex == slot.DescriptorPools.Count;
            if (isNew)
            {
                slot.DescriptorPools.Add(CreateDescriptorPool());
            }

            var info = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = slot.DescriptorPools[slot.DescriptorPoolIndex],
                DescriptorSetCount = 1,
                PSetLayouts = &layout
            };

            DescriptorSet set;
            var result = _vk.AllocateDescriptorSets(_device, &info, &set);
            if (result == Result.Success)
            {
                return set;
            }

            if (isNew)
            {
                result.Check("creating a descriptor set");
            }

            // The driver says that this pool is full; go on with the next.
            slot.DescriptorPoolIndex++;
            slot.Taken = (1, constants, buffers, images);
        }
    }

    private DescriptorPool CreateDescriptorPool()
    {
        var sizes = stackalloc DescriptorPoolSize[3];
        sizes[0] = new DescriptorPoolSize(DescriptorType.UniformBuffer, ConstantsPerPool);
        sizes[1] = new DescriptorPoolSize(DescriptorType.StorageBuffer, BuffersPerPool);
        sizes[2] = new DescriptorPoolSize(DescriptorType.CombinedImageSampler, ImagesPerPool);

        var info = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, MaxSets = SetsPerPool, PoolSizeCount = 3,
            PPoolSizes = sizes
        };

        DescriptorPool pool;
        _vk.CreateDescriptorPool(_device, &info, null, &pool).Check("creating a descriptor pool");
        return pool;
    }

    protected override void Draw(PrimitiveTopology topology, int vertexCount, int instanceCount)
    {
        _vk.CmdDraw(Commands(), (uint)vertexCount, (uint)instanceCount, 0, 0);
    }

    protected override void DrawIndexed(PrimitiveTopology topology, BackingBuffer indices, bool is16Bit,
        int indexCount, int firstIndex, int vertexOffset)
    {
        var commands = Commands();
        VkBuffer buffer = ((VulkanBuffer)indices).Handle;
        _vk.CmdBindIndexBuffer(commands, buffer, 0, is16Bit ? IndexType.Uint16 : IndexType.Uint32);
        _vk.CmdDrawIndexed(commands, (uint)indexCount, 1, (uint)firstIndex, vertexOffset, 0);
    }

    #endregion
}
