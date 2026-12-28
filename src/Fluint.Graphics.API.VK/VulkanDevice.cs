//
// VulkanDevice.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Silk.NET.Core;
using Silk.NET.Core.Contexts;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.EXT;
using Silk.NET.Vulkan.Extensions.KHR;
using VkFormat = Silk.NET.Vulkan.Format;

[assembly: GraphicsBackend("VK", Aliases = ["Vulkan"], Priority = 1)]

namespace Fluint.Graphics.API.VK;

/// <summary>
///     The Vulkan backend. It needs Vulkan 1.3, whose "dynamic rendering" and "synchronization 2" remove most of
///     the ceremony older versions ask for. On macOS it runs on MoltenVK, which translates to Metal.
///     <para>
///         The class is split by topic: this file starts and stops the device and submits work,
///         <c>VulkanDevice.Window.cs</c> deals with the window's images, <c>VulkanDevice.Drawing.cs</c> with
///         textures, render passes and draws.
///     </para>
///     <para>
///         Set the environment variable <c>FLUINT_VULKAN_VALIDATION=1</c> to have the Khronos validation layer
///         check every call, if it is installed. <c>FLUINT_VULKAN_LIBRARY</c> names a Vulkan library to use instead
///         of the default one.
///     </para>
/// </summary>
public sealed unsafe partial class VulkanDevice : ExplicitDevice
{
    private const string ValidationLayer = "VK_LAYER_KHRONOS_validation";
    private const string PortabilityEnumeration = "VK_KHR_portability_enumeration";
    private const string PortabilitySubset = "VK_KHR_portability_subset";

    // Objects each slot needs for itself, because the GPU may still be using those of the others.
    private sealed class SlotObjects
    {
        public readonly List<DescriptorPool> DescriptorPools = [];
        public Silk.NET.Vulkan.Semaphore ImageAcquired;
        public CommandBuffer Commands;
        public CommandPool CommandPool;
        public int DescriptorPoolIndex;

        /// <summary>What has been taken out of that pool: sets, and in them constants, buffers and images.</summary>
        public (int Sets, int Constants, int Buffers, int Images) Taken;
        public Fence Finished;
        public bool IsSubmitted;
    }

    private readonly SlotObjects[] _slotObjects = new SlotObjects[SlotCount];

    // The driver keeps a raw pointer to this delegate.
    private DebugUtilsMessengerCallbackFunctionEXT _debugCallback;
    private ExtDebugUtils _debugUtils;
    private DebugUtilsMessengerEXT _debugMessenger;
    private VkFormat _depthStencilFormat;
    private Device _device;
    private string _error;
    private Instance _instance;
    private bool _isRecording;
    private PhysicalDeviceMemoryProperties _memory;
    private PhysicalDevice _physicalDevice;
    private Queue _queue;
    private uint _queueFamily;
    private bool _supportsAnisotropy;
    private bool _supportsDepthClamp;
    private bool _supportsWireframe;
    private Vk _vk;

    public VulkanDevice(ModulePacket packet) : base(packet)
    {
    }

    public override string BackendName => "VK";

    internal Vk Api => _vk;

    internal Device Handle => _device;

    #region Start

    private void Start()
    {
        _vk = new Vk(LoadLibrary());
        CreateInstance();
    }

    private static INativeContext LoadLibrary()
    {
        var requested = Environment.GetEnvironmentVariable("FLUINT_VULKAN_LIBRARY");
        if (!string.IsNullOrEmpty(requested))
        {
            return new DefaultNativeContext(requested);
        }

        if (OperatingSystem.IsMacOS())
        {
            var moltenVk = NativeLibraries.Find("libMoltenVK.dylib") ??
                           throw new EngineApiException("VK", "libMoltenVK.dylib was not found next to the modules");
            // MoltenVK prints a page of information when it starts. 1 means errors only. It has to be set with the
            // C function: .NET's own environment variables are a copy that native code does not see.
            SetEnvironmentVariable("MVK_CONFIG_LOG_LEVEL", "1", 0);
            return new DefaultNativeContext(moltenVk);
        }

        // Elsewhere the graphics driver brings Vulkan and installs a loader under a fixed name.
        try
        {
            return new DefaultNativeContext(OperatingSystem.IsWindows() ? "vulkan-1.dll" : "libvulkan.so.1");
        }
        catch (Exception exception)
        {
            throw new EngineApiException("VK", $"this machine has no Vulkan driver ({exception.Message})");
        }
    }

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetEnvironmentVariable(string name, string value, int overwrite);

    private void CreateInstance()
    {
        uint count = 0;
        _vk.EnumerateInstanceExtensionProperties((byte*)null, &count, null);
        var properties = new ExtensionProperties[count];
        fixed (ExtensionProperties* pointer = properties)
        {
            _vk.EnumerateInstanceExtensionProperties((byte*)null, &count, pointer);
        }

        var available = properties.Select(property => Marshal.PtrToStringUTF8((nint)property.ExtensionName))
            .ToHashSet();

        var extensions = new List<string>(SurfaceExtensions());
        var flags = InstanceCreateFlags.None;
        var layers = new List<string>();

        if (available.Contains(PortabilityEnumeration))
        {
            // Without this, a loader hides devices that do not implement all of Vulkan, and MoltenVK is one.
            extensions.Add(PortabilityEnumeration);
            flags |= InstanceCreateFlags.EnumeratePortabilityBitKhr;
        }

        var validate = Environment.GetEnvironmentVariable("FLUINT_VULKAN_VALIDATION") == "1";
        if (validate)
        {
            if (HasLayer(ValidationLayer))
            {
                layers.Add(ValidationLayer);
                extensions.Add(ExtDebugUtils.ExtensionName);
            }
            else
            {
                Logger?.Warning("[{0}] {1} is not installed, so nothing is validated", BackendName, ValidationLayer);
                validate = false;
            }
        }

        using var extensionNames = new NativeStrings(extensions);
        using var layerNames = new NativeStrings(layers);
        using var name = new NativeStrings(["Fluint"]);

        var application = new ApplicationInfo
        {
            SType = StructureType.ApplicationInfo,
            PApplicationName = name.Pointer[0],
            PEngineName = name.Pointer[0],
            ApiVersion = Vk.Version13
        };

        var info = new InstanceCreateInfo
        {
            SType = StructureType.InstanceCreateInfo,
            Flags = flags,
            PApplicationInfo = &application,
            EnabledExtensionCount = (uint)extensions.Count,
            PpEnabledExtensionNames = extensionNames.Pointer,
            EnabledLayerCount = (uint)layers.Count,
            PpEnabledLayerNames = layerNames.Pointer
        };

        Instance instance;
        _vk.CreateInstance(&info, null, &instance).Check("creating the Vulkan instance");
        _instance = instance;
        _vk.CurrentInstance = instance;

        if (validate && _vk.TryGetInstanceExtension(_instance, out _debugUtils))
        {
            _debugCallback = OnDebugMessage;

            var messenger = new DebugUtilsMessengerCreateInfoEXT
            {
                SType = StructureType.DebugUtilsMessengerCreateInfoExt,
                MessageSeverity = DebugUtilsMessageSeverityFlagsEXT.WarningBitExt |
                                  DebugUtilsMessageSeverityFlagsEXT.ErrorBitExt,
                MessageType = DebugUtilsMessageTypeFlagsEXT.GeneralBitExt |
                              DebugUtilsMessageTypeFlagsEXT.ValidationBitExt,
                PfnUserCallback = _debugCallback
            };

            DebugUtilsMessengerEXT handle;
            _debugUtils.CreateDebugUtilsMessenger(_instance, &messenger, null, &handle).Check("enabling validation");
            _debugMessenger = handle;
            Logger?.Debug("[{0}] Validation layer enabled", BackendName);
        }
    }

    private bool HasLayer(string layer)
    {
        uint count = 0;
        _vk.EnumerateInstanceLayerProperties(&count, null);
        var layers = new LayerProperties[count];
        fixed (LayerProperties* pointer = layers)
        {
            _vk.EnumerateInstanceLayerProperties(&count, pointer);
        }

        return layers.Any(candidate => Marshal.PtrToStringUTF8((nint)candidate.LayerName) == layer);
    }

    private uint OnDebugMessage(DebugUtilsMessageSeverityFlagsEXT severity, DebugUtilsMessageTypeFlagsEXT types,
        DebugUtilsMessengerCallbackDataEXT* data, void* userData)
    {
        var text = Marshal.PtrToStringUTF8((nint)data->PMessage);

        // This runs inside a driver call, so it must not throw; ThrowOnError does that later.
        if (severity.HasFlag(DebugUtilsMessageSeverityFlagsEXT.ErrorBitExt))
        {
            Logger?.Error("[{0}] {1}", BackendName, text);
            _error ??= text;
        }
        else
        {
            Logger?.Warning("[{0}] {1}", BackendName, text);
        }

        return Vk.False;
    }

    /// <summary>
    ///     Picks a GPU and opens it. The window's surface already exists, because not every GPU of a machine can
    ///     show images on every window.
    /// </summary>
    private void CreateDevice()
    {
        uint count = 0;
        _vk.EnumeratePhysicalDevices(_instance, &count, null);
        var candidates = new PhysicalDevice[count];
        fixed (PhysicalDevice* pointer = candidates)
        {
            _vk.EnumeratePhysicalDevices(_instance, &count, pointer);
        }

        var rejected = new StringBuilder();
        var bestScore = -1;
        var bestName = "";

        foreach (var candidate in candidates)
        {
            PhysicalDeviceProperties properties;
            _vk.GetPhysicalDeviceProperties(candidate, &properties);
            var name = Marshal.PtrToStringUTF8((nint)properties.DeviceName);

            if (Unsuitable(candidate, properties, out var queueFamily) is { } reason)
            {
                rejected.Append($"\n{name}: {reason}");
                continue;
            }

            var score = properties.DeviceType switch
            {
                PhysicalDeviceType.DiscreteGpu => 3,
                PhysicalDeviceType.IntegratedGpu => 2,
                PhysicalDeviceType.VirtualGpu => 1,
                _ => 0
            };

            if (score > bestScore)
            {
                bestScore = score;
                bestName =
                    $"{name}, Vulkan {(uint)(Version32)properties.ApiVersion >> 22}.{((uint)(Version32)properties.ApiVersion >> 12) & 0x3FF}";
                _physicalDevice = candidate;
                _queueFamily = queueFamily;
            }
        }

        if (bestScore < 0)
        {
            throw new EngineApiException(BackendName, $"no suitable GPU was found.{rejected}");
        }

        Logger?.Information("[{0}] {1}", BackendName, bestName);

        PhysicalDeviceFeatures supported;
        _vk.GetPhysicalDeviceFeatures(_physicalDevice, &supported);
        _supportsWireframe = supported.FillModeNonSolid;
        _supportsDepthClamp = supported.DepthClamp;
        _supportsAnisotropy = supported.SamplerAnisotropy;

        var extensions = new List<string> { KhrSwapchain.ExtensionName };
        if (DeviceExtensions(_physicalDevice).Contains(PortabilitySubset))
        {
            extensions.Add(PortabilitySubset);
        }

        using var extensionNames = new NativeStrings(extensions);

        var priority = 1f;
        var queue = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo,
            QueueFamilyIndex = _queueFamily,
            QueueCount = 1,
            PQueuePriorities = &priority
        };

        var features13 = new PhysicalDeviceVulkan13Features
        {
            SType = StructureType.PhysicalDeviceVulkan13Features,
            DynamicRendering = true,
            Synchronization2 = true
        };

        var features = new PhysicalDeviceFeatures
        {
            FillModeNonSolid = supported.FillModeNonSolid,
            DepthClamp = supported.DepthClamp,
            SamplerAnisotropy = supported.SamplerAnisotropy
        };

        var info = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo,
            PNext = &features13,
            QueueCreateInfoCount = 1,
            PQueueCreateInfos = &queue,
            EnabledExtensionCount = (uint)extensions.Count,
            PpEnabledExtensionNames = extensionNames.Pointer,
            PEnabledFeatures = &features
        };

        Device device;
        _vk.CreateDevice(_physicalDevice, &info, null, &device).Check("opening the GPU");
        _device = device;
        _vk.CurrentDevice = device;

        Queue handle;
        _vk.GetDeviceQueue(_device, _queueFamily, 0, &handle);
        _queue = handle;

        PhysicalDeviceMemoryProperties memory;
        _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice, &memory);
        _memory = memory;

        // Of the two formats with depth and stencil, every GPU has to support at least one.
        _depthStencilFormat = SupportsDepth(VkFormat.D24UnormS8Uint)
            ? VkFormat.D24UnormS8Uint
            : VkFormat.D32SfloatS8Uint;

        for (var i = 0; i < SlotCount; i++)
        {
            _slotObjects[i] = CreateSlotObjects();
        }
    }

    /// <summary>
    ///     Why a GPU cannot be used, or null when it can.
    /// </summary>
    private string Unsuitable(PhysicalDevice candidate, in PhysicalDeviceProperties properties, out uint queueFamily)
    {
        queueFamily = 0;

        if (properties.ApiVersion < Vk.Version13)
        {
            return "its driver is older than Vulkan 1.3";
        }

        if (!DeviceExtensions(candidate).Contains(KhrSwapchain.ExtensionName))
        {
            return "it cannot show images on a screen";
        }

        var features13 = new PhysicalDeviceVulkan13Features
        {
            SType = StructureType.PhysicalDeviceVulkan13Features
        };
        var features = new PhysicalDeviceFeatures2
        {
            SType = StructureType.PhysicalDeviceFeatures2, PNext = &features13
        };
        _vk.GetPhysicalDeviceFeatures2(candidate, &features);

        if (!features13.DynamicRendering || !features13.Synchronization2)
        {
            return "it lacks dynamic rendering or synchronization2";
        }

        uint count = 0;
        _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &count, null);
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* pointer = families)
        {
            _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &count, pointer);
        }

        for (var i = 0u; i < count; i++)
        {
            Bool32 canPresent;
            _surfaceApi.GetPhysicalDeviceSurfaceSupport(candidate, i, _surface, &canPresent);

            if (families[i].QueueFlags.HasFlag(QueueFlags.GraphicsBit) && canPresent)
            {
                queueFamily = i;
                return null;
            }
        }

        return "no queue can both draw and show images in this window";
    }

    private HashSet<string> DeviceExtensions(PhysicalDevice candidate)
    {
        uint count = 0;
        _vk.EnumerateDeviceExtensionProperties(candidate, (byte*)null, &count, null);
        var properties = new ExtensionProperties[count];
        fixed (ExtensionProperties* pointer = properties)
        {
            _vk.EnumerateDeviceExtensionProperties(candidate, (byte*)null, &count, pointer);
        }

        return properties.Select(property => Marshal.PtrToStringUTF8((nint)property.ExtensionName)).ToHashSet();
    }

    private bool SupportsDepth(VkFormat format)
    {
        FormatProperties properties;
        _vk.GetPhysicalDeviceFormatProperties(_physicalDevice, format, &properties);
        return properties.OptimalTilingFeatures.HasFlag(FormatFeatureFlags.DepthStencilAttachmentBit);
    }

    private SlotObjects CreateSlotObjects()
    {
        var slot = new SlotObjects();

        var poolInfo = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            Flags = CommandPoolCreateFlags.TransientBit,
            QueueFamilyIndex = _queueFamily
        };
        CommandPool pool;
        _vk.CreateCommandPool(_device, &poolInfo, null, &pool).Check("creating a command pool");
        slot.CommandPool = pool;

        var bufferInfo = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = pool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1
        };
        CommandBuffer commands;
        _vk.AllocateCommandBuffers(_device, &bufferInfo, &commands).Check("creating a command buffer");
        slot.Commands = commands;

        var fenceInfo = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
        Fence fence;
        _vk.CreateFence(_device, &fenceInfo, null, &fence).Check("creating a fence");
        slot.Finished = fence;

        slot.ImageAcquired = CreateSemaphore();
        return slot;
    }

    private Silk.NET.Vulkan.Semaphore CreateSemaphore()
    {
        var info = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        Silk.NET.Vulkan.Semaphore semaphore;
        _vk.CreateSemaphore(_device, &info, null, &semaphore).Check("creating a semaphore");
        return semaphore;
    }

    #endregion

    #region Submission

    /// <summary>
    ///     The command buffer being filled, started on first use.
    /// </summary>
    private CommandBuffer Commands()
    {
        var slot = _slotObjects[CurrentSlot];

        if (!_isRecording)
        {
            _vk.ResetCommandPool(_device, slot.CommandPool, CommandPoolResetFlags.None)
                .Check("resetting a command pool");

            var info = new CommandBufferBeginInfo
            {
                SType = StructureType.CommandBufferBeginInfo,
                Flags = CommandBufferUsageFlags.OneTimeSubmitBit
            };
            _vk.BeginCommandBuffer(slot.Commands, &info).Check("starting a command buffer");
            _isRecording = true;
        }

        return slot.Commands;
    }

    protected override void SubmitCommands(int slot)
    {
        if (!_isRecording)
        {
            return;
        }

        _isRecording = false;
        var objects = _slotObjects[slot];
        _vk.EndCommandBuffer(objects.Commands).Check("finishing a command buffer");

        var commands = new CommandBufferSubmitInfo
        {
            SType = StructureType.CommandBufferSubmitInfo, CommandBuffer = objects.Commands
        };

        // Two waits the GPU does by itself: the window's image must have been released by the display before it is
        // drawn into, and it must have been drawn before the display shows it.
        var wait = new SemaphoreSubmitInfo
        {
            SType = StructureType.SemaphoreSubmitInfo,
            Semaphore = _imageAcquired,
            StageMask = PipelineStageFlags2.AllCommandsBit
        };
        var signal = new SemaphoreSubmitInfo
        {
            SType = StructureType.SemaphoreSubmitInfo,
            Semaphore = _imageDrawn,
            StageMask = PipelineStageFlags2.AllCommandsBit
        };

        var submit = new SubmitInfo2
        {
            SType = StructureType.SubmitInfo2,
            CommandBufferInfoCount = 1,
            PCommandBufferInfos = &commands,
            WaitSemaphoreInfoCount = _imageAcquired.Handle != 0 ? 1u : 0u,
            PWaitSemaphoreInfos = &wait,
            SignalSemaphoreInfoCount = _imageDrawn.Handle != 0 ? 1u : 0u,
            PSignalSemaphoreInfos = &signal
        };

        _vk.QueueSubmit2(_queue, 1, &submit, objects.Finished).Check("submitting work to the GPU");
        objects.IsSubmitted = true;
        _imageAcquired = default;
        _imageDrawn = default;
    }

    protected override void WaitForSlot(int slot)
    {
        var objects = _slotObjects[slot];
        if (!objects.IsSubmitted)
        {
            return;
        }

        var fence = objects.Finished;
        _vk.WaitForFences(_device, 1, &fence, true, ulong.MaxValue).Check("waiting for the GPU");
        _vk.ResetFences(_device, 1, &fence).Check("resetting a fence");
        objects.IsSubmitted = false;

        foreach (var pool in objects.DescriptorPools)
        {
            _vk.ResetDescriptorPool(_device, pool, 0);
        }

        objects.DescriptorPoolIndex = 0;
        objects.Taken = default;
    }

    protected override bool IsSlotDone(int slot)
    {
        return !_slotObjects[slot].IsSubmitted || _vk.GetFenceStatus(_device, _slotObjects[slot].Finished) == Result.Success;
    }

    public override void DiscardStaleErrors()
    {
        _error = null;
    }

    public override void ThrowOnError(string where)
    {
        if (_error == null)
        {
            return;
        }

        var error = _error;
        _error = null;
        throw new EngineApiException(BackendName, $"{where}: {error}");
    }

    protected override void DisposeDevice()
    {
        if (_device.Handle != 0)
        {
            _vk.DeviceWaitIdle(_device);
            base.DisposeDevice();

            DestroySwapchain();

            foreach (var sampler in _samplers.Values)
            {
                _vk.DestroySampler(_device, sampler, null);
            }

            foreach (var slot in _slotObjects)
            {
                foreach (var pool in slot.DescriptorPools)
                {
                    _vk.DestroyDescriptorPool(_device, pool, null);
                }

                _vk.DestroySemaphore(_device, slot.ImageAcquired, null);
                _vk.DestroyFence(_device, slot.Finished, null);
                _vk.DestroyCommandPool(_device, slot.CommandPool, null);
            }

            _vk.DestroyDevice(_device, null);
            _device = default;
        }

        if (_instance.Handle != 0)
        {
            DestroySurface();
            _debugUtils?.DestroyDebugUtilsMessenger(_instance, _debugMessenger, null);
            _vk.DestroyInstance(_instance, null);
            _instance = default;
        }

        // The library stays loaded: unloading a driver that may still have threads running is asking for trouble.
    }

    #endregion

    /// <summary>
    ///     A list of texts in the form C functions take: an array of pointers to zero-terminated UTF-8.
    /// </summary>
    private readonly ref struct NativeStrings : IDisposable
    {
        private readonly int _count;

        public NativeStrings(IReadOnlyList<string> strings)
        {
            _count = strings.Count;
            Pointer = (byte**)NativeMemory.Alloc((nuint)Math.Max(_count, 1), (nuint)sizeof(byte*));

            for (var i = 0; i < _count; i++)
            {
                Pointer[i] = (byte*)Marshal.StringToCoTaskMemUTF8(strings[i]);
            }
        }

        public byte** Pointer
        {
            get;
        }

        public void Dispose()
        {
            for (var i = 0; i < _count; i++)
            {
                Marshal.FreeCoTaskMem((nint)Pointer[i]);
            }

            NativeMemory.Free(Pointer);
        }
    }
}
