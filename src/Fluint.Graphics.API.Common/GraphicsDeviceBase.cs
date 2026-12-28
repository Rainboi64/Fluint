//
// GraphicsDeviceBase.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Graphics.API.Common.Windowing;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Windowing.Desktop;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     The part of a device that is the same for every API: it knows which resources are alive, which texture view
///     belongs to which id, and it is what the window talks to once per frame.
///     <para>
///         A device may only be used on the main thread. Only shaders and pipelines can be created on another one, where
///         <see cref="IGraphicsFactory.CanCompileAnywhere" /> says so.
///     </para>
/// </summary>
public abstract class GraphicsDeviceBase : IGraphicsDevice
{
    private readonly ModulePacket _packet;
    private readonly List<GraphicsResource> _resources = [];
    private readonly Dictionary<nint, BackendTextureView> _views = [];
    private ILogger _logger;
    private nint _nextViewId = 1;

    protected GraphicsDeviceBase(ModulePacket packet)
    {
        _packet = packet;
    }

    public abstract string BackendName
    {
        get;
    }

    public abstract bool IsTextureOriginBottomLeft
    {
        get;
    }

    public int LiveResourceCount => _resources.Count;

    /// <summary>
    ///     How long the graphics card has worked in total on what it has finished, in milliseconds, or 0 when the
    ///     backend cannot say. For measuring: compare it before and after.
    /// </summary>
    public virtual double GpuMilliseconds => 0;

    /// <summary>
    ///     Memory of the graphics card that is in use, in bytes, or 0 when the backend cannot say. For measuring.
    /// </summary>
    public virtual long GpuMemory => 0;

    public bool IsDisposed
    {
        get;
        private set;
    }

    public ILogger Logger
    {
        get => _logger ??= _packet?.GetSingleton<ILogger>();
        set => _logger = value;
    }

    /// <summary>
    ///     The backend device behind the <see cref="IGraphicsDevice" /> the module system handed out.
    /// </summary>
    public static GraphicsDeviceBase From(IGraphicsDevice device)
    {
        return device as GraphicsDeviceBase ?? throw new EngineApiException("Graphics",
            $"the active graphics device ({device?.BackendName ?? "none"}) does not derive from GraphicsDeviceBase");
    }

    #region Window

    /// <summary>
    ///     Called before the window exists: the device asks for what it needs, such as an OpenGL context of a
    ///     certain version, or no context at all.
    /// </summary>
    public abstract void ConfigureWindow(NativeWindowSettings settings);

    /// <summary>
    ///     Called once, right after the window was created. The device starts here, not in its constructor.
    /// </summary>
    public abstract void AttachWindow(NativeWindow window);

    /// <summary>
    ///     The same for a place to draw that is no window of the desktop, such as the canvas of a page.
    /// </summary>
    public virtual void AttachSurface(IWindowSurface surface)
    {
        throw new EngineApiException(BackendName, "this backend only draws into windows of the desktop");
    }

    /// <summary>
    ///     Makes the window's next image available as the default render target and clears it.
    /// </summary>
    public abstract void BeginFrame(Color4 clearColor);

    /// <summary>
    ///     Shows the image that was drawn since <see cref="BeginFrame" />.
    /// </summary>
    public abstract void EndFrame();

    public abstract void SetVSync(bool enabled);

    /// <summary>
    ///     The window's current image between <see cref="BeginFrame" /> and <see cref="EndFrame" />, for backends
    ///     that have a view of it; OpenGL's window has none and returns null.
    /// </summary>
    public virtual BackendTextureView BackBuffer => null;

    /// <summary>
    ///     Lets <see cref="ReadTexture" /> read <see cref="BackBuffer" />. Off by default because the display can
    ///     show an image faster when it knows nobody else reads it. Set before the window is attached.
    /// </summary>
    public bool IsBackBufferReadable
    {
        get;
        init;
    }

    #endregion

    public abstract byte[] ReadTexture(TextureView view);

    public abstract IReadback CreateReadback();

    /// <summary>
    ///     Forgets errors that were raised before this point, so they are not blamed on what comes next.
    /// </summary>
    public virtual void DiscardStaleErrors()
    {
    }

    /// <summary>
    ///     Throws if the API reported an error that has not been thrown yet.
    /// </summary>
    public abstract void ThrowOnError(string where);

    #region Resource factories used by the shared code

    public abstract ITexture CreateTexture(in TextureDescription description);

    /// <summary>
    ///     A depth-stencil buffer that is only rendered into, never sampled.
    /// </summary>
    public abstract IDepthBuffer CreateDepthBuffer(int width, int height, Format format, int samples = 1);

    public abstract ICommandList CreateCommandList();

    #endregion

    #region Bookkeeping

    internal void Register(GraphicsResource resource)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        lock (_resources)
        {
            _resources.Add(resource);
        }
    }

    internal void Unregister(GraphicsResource resource)
    {
        lock (_resources)
        {
            _resources.Remove(resource);
        }
    }

    internal nint RegisterView(BackendTextureView view)
    {
        var id = _nextViewId++;
        _views.Add(id, view);
        return id;
    }

    /// <summary>
    ///     The view with this <see cref="TextureView.Id" />, or null when its texture has been disposed.
    /// </summary>
    public BackendTextureView FindView(nint id)
    {
        return _views.TryGetValue(id, out var view) ? view : null;
    }

    /// <summary>
    ///     A texture that owns <paramref name="view" /> is going away.
    /// </summary>
    protected internal virtual void ForgetView(BackendTextureView view)
    {
        _views.Remove(view.Id);
    }

    /// <summary>
    ///     Releases every resource that is still alive, newest first, and then the device itself.
    /// </summary>
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        if (_resources.Count > 0)
        {
            var summary = string.Join(", ", _resources
                .GroupBy(resource => resource.GetType().Name)
                .OrderBy(group => group.Key)
                .Select(group => $"{group.Count()} {group.Key}"));

            Logger?.Debug("[{0}] Releasing {1} resources that were still alive at shutdown: {2}", BackendName,
                _resources.Count, summary);
        }

        // Dispose removes the resource from the list, so walk a copy.
        var alive = _resources.ToArray();
        for (var i = alive.Length - 1; i >= 0; i--)
        {
            alive[i].Dispose();
        }

        IsDisposed = true;
        DisposeDevice();
    }

    /// <summary>
    ///     Releases what the device itself created. Every resource is already gone.
    /// </summary>
    protected abstract void DisposeDevice();

    #endregion
}

/// <summary>
///     Everything needed to create a texture.
/// </summary>
public readonly record struct TextureDescription(
    int Width,
    int Height,
    Format Format,
    Filter Filter,
    TextureAddressMode AddressMode,
    bool HasMipMaps,
    TextureViewType Usage,
    int Samples = 1)
{
    public int MipLevels => HasMipMaps ? (int)Math.Floor(Math.Log2(Math.Max(Width, Height))) + 1 : 1;

    public void Validate()
    {
        if (Width <= 0 || Height <= 0)
        {
            throw new ArgumentException($"A texture needs a positive size, not {Width}x{Height}.");
        }

        if (Samples is not (1 or 4))
        {
            throw new ArgumentException($"A pixel can have 1 or 4 samples, not {Samples}.");
        }
    }

    /// <summary>
    ///     The GPU copies exactly width * height pixels from the pointer it is given and has no idea how long the
    ///     array behind it is, so every backend checks before uploading.
    /// </summary>
    public int CheckUploadSize(long providedBytes)
    {
        var required = (long)Width * Height * TextureFormats.BytesPerPixel(Format);
        if (providedBytes < required)
        {
            throw new ArgumentException(
                $"A {Width}x{Height} {Format} texture needs {required} bytes but only {providedBytes} were supplied.");
        }

        return checked((int)required);
    }

    /// <summary>
    ///     The same for some rows of it.
    /// </summary>
    /// <returns>Where they begin and how long they are, in bytes.</returns>
    public (int From, int Size) CheckRows(long providedBytes, int first, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Height - first);
        if (HasMipMaps)
        {
            throw new InvalidOperationException("Rows cannot be replaced in a texture with mipmaps: all of its smaller images would be wrong.");
        }

        var row = CheckUploadSize(providedBytes) / Height;
        return (first * row, count * row);
    }
}

public static class TextureFormats
{
    public static int BytesPerPixel(Format format)
    {
        return format switch
        {
            Format.R8UNorm => 1,
            Format.R16UInt => 2,
            Format.R8G8B8UNorm => 3,
            Format.R8G8B8A8UNorm or Format.R32UInt or Format.R16G16Float or Format.R32Float or Format.D32Float
                or Format.D24UnormS8UInt => 4,
            Format.R16G16B16A16Float or Format.R32G32Float => 8,
            Format.R32G32B32Float => 12,
            Format.R32G32B32A32Float => 16,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
        };
    }

    public static bool IsDepth(Format format)
    {
        return format is Format.D24UnormS8UInt or Format.D32Float;
    }

    public static bool HasStencil(Format format)
    {
        return format is Format.D24UnormS8UInt;
    }
}

public interface IDepthBuffer : IDisposable
{
    TextureView View
    {
        get;
    }
}
