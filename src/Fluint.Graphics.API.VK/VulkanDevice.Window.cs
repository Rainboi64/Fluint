//
// VulkanDevice.Window.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Linq;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.MacOS;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.EXT;
using Silk.NET.Vulkan.Extensions.KHR;
using Format = Fluint.Layer.Graphics.API.Format;
using Image = Silk.NET.Vulkan.Image;
using VkFormat = Silk.NET.Vulkan.Format;

namespace Fluint.Graphics.API.VK;

public sealed unsafe partial class VulkanDevice
{
    private VulkanTextureView _backBuffer;
    private VulkanImage[] _images = [];
    private Silk.NET.Vulkan.Semaphore[] _imagesDrawn = [];

    // Set between BeginFrame and the submission that uses them; see SubmitCommands.
    private Silk.NET.Vulkan.Semaphore _imageAcquired;
    private Silk.NET.Vulkan.Semaphore _imageDrawn;

    private uint _imageIndex;
    private bool _isOutOfDate = true;
    private nint _metalLayer;
    private VulkanTexture _spareTarget;
    private SurfaceKHR _surface;
    private KhrSurface _surfaceApi;
    private SwapchainKHR _swapchain;
    private KhrSwapchain _swapchainApi;
    private Extent2D _swapchainExtent;
    private VkFormat _swapchainFormat;
    private bool _vSync = true;
    private NativeWindow _window;
    private int _windowHeight;
    private int _windowWidth;

    public override BackendTextureView BackBuffer => _backBuffer;

    public override void AttachWindow(NativeWindow window)
    {
        _window = window;
        Start();

        if (!_vk.TryGetInstanceExtension(_instance, out _surfaceApi))
        {
            throw new EngineApiException(BackendName, "the driver cannot show images in a window");
        }

        CreateSurface();
        CreateDevice();

        if (!_vk.TryGetDeviceExtension(_instance, _device, out _swapchainApi))
        {
            throw new EngineApiException(BackendName, "the GPU cannot show images in a window");
        }
    }

    private static string[] SurfaceExtensions()
    {
        return OperatingSystem.IsMacOS()
            ? [KhrSurface.ExtensionName, ExtMetalSurface.ExtensionName]
            : GLFW.GetRequiredInstanceExtensions();
    }

    /// <summary>
    ///     A surface is Vulkan's name for a window it can draw into.
    /// </summary>
    private void CreateSurface()
    {
        if (OperatingSystem.IsMacOS())
        {
            // GLFW can do this too, but it looks for a system-wide Vulkan installation first, and a Mac has none.
            _metalLayer = ObjC.AttachMetalLayer(GLFW.GetCocoaWindow(_window.WindowPtr));

            var layer = _metalLayer;
            var info = new MetalSurfaceCreateInfoEXT
            {
                SType = StructureType.MetalSurfaceCreateInfoExt, PLayer = (nint*)layer
            };

            if (!_vk.TryGetInstanceExtension(_instance, out ExtMetalSurface metal))
            {
                throw new EngineApiException(BackendName, "MoltenVK offers no Metal surface");
            }

            SurfaceKHR surface;
            metal.CreateMetalSurface(_instance, &info, null, &surface).Check("creating the window surface");
            _surface = surface;
            return;
        }

        var result = GLFW.CreateWindowSurface(new VkHandle(_instance.Handle), _window.WindowPtr, null,
            out var handle);
        ((Result)result).Check("creating the window surface");
        _surface = new SurfaceKHR((ulong)handle.Handle);
    }

    private void DestroySurface()
    {
        if (_surface.Handle != 0)
        {
            _surfaceApi.DestroySurface(_instance, _surface, null);
            _surface = default;
        }

        if (_metalLayer != 0)
        {
            ObjC.Release(_metalLayer);
            _metalLayer = 0;
        }
    }

    public override void SetVSync(bool enabled)
    {
        if (_vSync != enabled)
        {
            // How images wait for the display is fixed when the swap chain is created.
            _vSync = enabled;
            _isOutOfDate = true;
        }
    }

    public override void BeginFrame(Color4 clearColor)
    {
        GLFW.GetFramebufferSize(_window.WindowPtr, out var width, out var height);

        if (width != _windowWidth || height != _windowHeight)
        {
            _windowWidth = width;
            _windowHeight = height;
            _isOutOfDate = true;
        }

        SetRenderTargets([], null);

        if (AcquireImage())
        {
            _backBuffer = new VulkanTextureView(this, null, _images[_imageIndex], TextureViewType.RenderTarget,
                (int)_swapchainExtent.Width, (int)_swapchainExtent.Height, Format.R8G8B8A8UNorm, default);
        }
        else
        {
            // Draw the frame anyway, into a texture nobody sees, so the rest of the program need not know.
            _spareTarget?.Dispose();
            _spareTarget = new VulkanTexture(this, new TextureDescription(Math.Max(width, 1), Math.Max(height, 1),
                Format.R8G8B8A8UNorm, Fluint.Layer.Graphics.API.Filter.Nearest, TextureAddressMode.Clamp, false,
                TextureViewType.RenderTarget));
            _backBuffer = (VulkanTextureView)_spareTarget.View;
        }

        ClearColor(null, clearColor);
    }

    /// <summary>
    ///     Gets the next image to draw into. False while the window cannot be drawn to, for example minimised.
    /// </summary>
    private bool AcquireImage()
    {
        // An image can turn out to be outdated only when it is asked for, so there is one retry.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (_isOutOfDate && !CreateSwapchain())
            {
                return false;
            }

            // The semaphore of this slot is free: the submission that waited for it last has finished.
            var acquired = _slotObjects[CurrentSlot].ImageAcquired;
            uint index;
            var result = _swapchainApi.AcquireNextImage(_device, _swapchain, 1_000_000_000, acquired, default,
                &index);

            switch (result)
            {
                case Result.Success:
                case Result.SuboptimalKhr:
                    _isOutOfDate = result == Result.SuboptimalKhr;
                    _imageAcquired = acquired;
                    _imageIndex = index;
                    return true;
                case Result.Timeout:
                case Result.NotReady:
                    return false;
                case Result.ErrorOutOfDateKhr:
                    _isOutOfDate = true;
                    break;
                default:
                    result.Check("getting an image to draw into");
                    break;
            }
        }

        return false;
    }

    public override void EndFrame()
    {
        FinishPasses();

        if (_backBuffer == null || _backBuffer.Owner != null)
        {
            _backBuffer = null;
            Flush(false);
            return;
        }

        Transition(_backBuffer.Image, ImageLayout.PresentSrcKhr);
        ForgetView(_backBuffer);
        _backBuffer = null;

        var drawn = _imagesDrawn[_imageIndex];
        _imageDrawn = drawn;
        Flush(false);

        var swapchain = _swapchain;
        var index = _imageIndex;
        var info = new PresentInfoKHR
        {
            SType = StructureType.PresentInfoKhr,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &drawn,
            SwapchainCount = 1,
            PSwapchains = &swapchain,
            PImageIndices = &index
        };

        var result = _swapchainApi.QueuePresent(_queue, &info);
        if (result is Result.ErrorOutOfDateKhr or Result.SuboptimalKhr)
        {
            _isOutOfDate = true;
        }
        else
        {
            result.Check("showing the frame");
        }
    }

    /// <summary>
    ///     Creates the set of images the window cycles through, replacing the previous set. False when the window
    ///     has no area.
    /// </summary>
    private bool CreateSwapchain()
    {
        SurfaceCapabilitiesKHR capabilities;
        _surfaceApi.GetPhysicalDeviceSurfaceCapabilities(_physicalDevice, _surface, &capabilities)
            .Check("asking about the window");

        // Some systems dictate the size; the others answer with this marker and take what they are given.
        var extent = capabilities.CurrentExtent.Width != uint.MaxValue
            ? capabilities.CurrentExtent
            : new Extent2D(
                Math.Clamp((uint)_windowWidth, capabilities.MinImageExtent.Width, capabilities.MaxImageExtent.Width),
                Math.Clamp((uint)_windowHeight, capabilities.MinImageExtent.Height,
                    capabilities.MaxImageExtent.Height));

        if (extent.Width == 0 || extent.Height == 0)
        {
            return false;
        }

        var format = ChooseFormat();
        var imageCount = Math.Max(capabilities.MinImageCount + 1, SlotCount);
        if (capabilities.MaxImageCount != 0)
        {
            imageCount = Math.Min(imageCount, capabilities.MaxImageCount);
        }

        var usage = ImageUsageFlags.ColorAttachmentBit;
        if (IsBackBufferReadable && capabilities.SupportedUsageFlags.HasFlag(ImageUsageFlags.TransferSrcBit))
        {
            usage |= ImageUsageFlags.TransferSrcBit;
        }

        var alpha = capabilities.SupportedCompositeAlpha.HasFlag(CompositeAlphaFlagsKHR.OpaqueBitKhr)
            ? CompositeAlphaFlagsKHR.OpaqueBitKhr
            : CompositeAlphaFlagsKHR.InheritBitKhr;

        _vk.DeviceWaitIdle(_device);

        var old = _swapchain;
        var info = new SwapchainCreateInfoKHR
        {
            SType = StructureType.SwapchainCreateInfoKhr,
            Surface = _surface,
            MinImageCount = imageCount,
            ImageFormat = format.Format,
            ImageColorSpace = format.ColorSpace,
            ImageExtent = extent,
            ImageArrayLayers = 1,
            ImageUsage = usage,
            ImageSharingMode = SharingMode.Exclusive,
            PreTransform = capabilities.CurrentTransform,
            CompositeAlpha = alpha,
            PresentMode = ChoosePresentMode(),
            Clipped = true,
            OldSwapchain = old
        };

        SwapchainKHR swapchain;
        _swapchainApi.CreateSwapchain(_device, &info, null, &swapchain).Check("creating the window's images");

        DestroySwapchain();
        _swapchain = swapchain;
        _swapchainExtent = extent;
        _swapchainFormat = format.Format;

        uint count = 0;
        _swapchainApi.GetSwapchainImages(_device, _swapchain, &count, null);
        var images = new Image[count];
        fixed (Image* pointer = images)
        {
            _swapchainApi.GetSwapchainImages(_device, _swapchain, &count, pointer);
        }

        _images = images.Select(image => new VulkanImage(this, image, _swapchainFormat, ImageAspectFlags.ColorBit, 1))
            .ToArray();
        _imagesDrawn = images.Select(_ => CreateSemaphore()).ToArray();
        _isOutOfDate = false;

        Logger?.Debug("[{0}] {1} window images of {2}", BackendName, count, $"{extent.Width}x{extent.Height}");
        return true;
    }

    private void DestroySwapchain()
    {
        foreach (var image in _images)
        {
            _vk.DestroyImageView(_device, image.View, null);
        }

        foreach (var semaphore in _imagesDrawn)
        {
            _vk.DestroySemaphore(_device, semaphore, null);
        }

        _images = [];
        _imagesDrawn = [];

        if (_swapchain.Handle != 0)
        {
            _swapchainApi.DestroySwapchain(_device, _swapchain, null);
            _swapchain = default;
        }
    }

    private SurfaceFormatKHR ChooseFormat()
    {
        uint count = 0;
        _surfaceApi.GetPhysicalDeviceSurfaceFormats(_physicalDevice, _surface, &count, null);
        var formats = new SurfaceFormatKHR[count];
        fixed (SurfaceFormatKHR* pointer = formats)
        {
            _surfaceApi.GetPhysicalDeviceSurfaceFormats(_physicalDevice, _surface, &count, pointer);
        }

        // A plain format, not an "sRGB" one: Fluint's colours are already meant for the screen and must not be
        // converted a second time. The other backends do the same.
        foreach (var wanted in new[] { VkFormat.B8G8R8A8Unorm, VkFormat.R8G8B8A8Unorm })
        {
            foreach (var format in formats)
            {
                if (format.Format == wanted && format.ColorSpace == ColorSpaceKHR.SpaceSrgbNonlinearKhr)
                {
                    return format;
                }
            }
        }

        return formats[0];
    }

    private PresentModeKHR ChoosePresentMode()
    {
        if (_vSync)
        {
            // The only mode every driver has to offer: images queue up and are shown one per screen refresh.
            return PresentModeKHR.FifoKhr;
        }

        uint count = 0;
        _surfaceApi.GetPhysicalDeviceSurfacePresentModes(_physicalDevice, _surface, &count, null);
        var modes = new PresentModeKHR[count];
        fixed (PresentModeKHR* pointer = modes)
        {
            _surfaceApi.GetPhysicalDeviceSurfacePresentModes(_physicalDevice, _surface, &count, pointer);
        }

        foreach (var wanted in new[] { PresentModeKHR.ImmediateKhr, PresentModeKHR.MailboxKhr })
        {
            if (modes.Contains(wanted))
            {
                return wanted;
            }
        }

        return PresentModeKHR.FifoKhr;
    }
}
