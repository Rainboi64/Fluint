//
// GLDevice.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.GraphicsLibraryFramework;
using ErrorCode = OpenTK.Graphics.OpenGL4.ErrorCode;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     The OpenGL device shared by every OpenGL backend. It does three jobs:
///     <list type="number">
///         <item>
///             It describes the backend: which context version to ask the window for and which <c>#version</c>
///             line to put in front of shaders.
///         </item>
///         <item>
///             It is the "dialect": the virtual methods below are the handful of operations where OpenGL 3.3
///             ("bind an object, then edit whatever is bound") and OpenGL 4.5+ ("edit the object by name", called
///             direct state access or DSA) need different calls. This class holds the 3.3 version; a newer backend
///             overrides only these.
///         </item>
///         <item>
///             It owns every resource created through it and releases whatever is still alive on
///             <see cref="Dispose" />.
///         </item>
///     </list>
///     <para>
///         This base class deliberately does not implement <see cref="IGraphicsDevice" /> itself. Fluint's module
///         scanner registers every class that implements a module interface, abstract ones included, so an
///         abstract device here would compete with the real backend for the <see cref="IGraphicsDevice" /> slot.
///         The concrete backend class declares the interface; this class supplies the members.
///     </para>
///     <para>
///         Like all of OpenGL, a device may only be used on the thread that owns the context.
///     </para>
/// </summary>
public abstract class GLDevice : IDisposable
{
    // The driver keeps a raw function pointer to this delegate, so it must stay reachable for as long as the
    // context lives; a local or a lambda would be collected.
    private DebugProc _debugCallback;

    private readonly HashSet<string> _extensions = [];
    private readonly List<FramebufferEntry> _framebuffers = [];
    private readonly ModulePacket _packet;
    private readonly List<GLResource> _resources = [];
    private bool _disposed;
    private ILogger _logger;
    private string _pendingDebugError;

    protected GLDevice(ModulePacket packet)
    {
        _packet = packet;
        ValidateEveryCommand = Environment.GetEnvironmentVariable("FLUINT_GL_VALIDATE") == "1";
    }

    public abstract string BackendName
    {
        get;
    }

    /// <summary>
    ///     The lowest OpenGL version this backend's calls need. The window asks for a context of exactly this
    ///     version; the driver may hand back a newer, compatible one (macOS answers a 3.3 request with 4.1).
    /// </summary>
    public abstract Version ContextVersion
    {
        get;
    }

    /// <summary>
    ///     The first line of every shader, for example <c>#version 330 core</c>.
    /// </summary>
    public abstract string GlslVersionDirective
    {
        get;
    }

    /// <summary>
    ///     macOS only creates core contexts that are also forward compatible, so that flag is always present.
    /// </summary>
    public virtual ContextFlags ContextFlags => ContextFlags.ForwardCompatible;

    public bool IsTextureOriginBottomLeft => true;

    public int LiveResourceCount => _resources.Count;

    /// <summary>
    ///     The version of the context that was actually created; null until <see cref="InitializeContext" /> ran.
    /// </summary>
    public Version ActualVersion
    {
        get;
        private set;
    }

    /// <summary>
    ///     True when the driver reports errors through a callback (OpenGL 4.3 or the KHR_debug extension). When it
    ///     is false, errors are found by asking <c>glGetError</c> once per pass.
    /// </summary>
    public bool IsDebugOutputActive
    {
        get;
        private set;
    }

    /// <summary>
    ///     Checks for errors after every single command instead of once per pass. Slow, but it names the exact
    ///     command that failed. Set the environment variable <c>FLUINT_GL_VALIDATE=1</c> to turn it on.
    /// </summary>
    public bool ValidateEveryCommand
    {
        get;
        set;
    }

    public ILogger Logger
    {
        get => _logger ??= _packet?.GetSingleton<ILogger>();
        set => _logger = value;
    }

    /// <summary>
    ///     The device behind the <see cref="IGraphicsDevice" /> the module system handed out, or a clear error when
    ///     OpenGL code is running without an OpenGL backend.
    /// </summary>
    public static GLDevice From(IGraphicsDevice device)
    {
        return device as GLDevice ?? throw new EngineApiException("OpenGL",
            $"the active graphics device ({device?.BackendName ?? "none"}) is not an OpenGL device");
    }

    #region Context

    /// <summary>
    ///     Called once, right after the window created the context: checks that the context is new enough and
    ///     turns on the driver's debug output where it exists.
    /// </summary>
    public void InitializeContext()
    {
        ActualVersion = new Version(GL.GetInteger(GetPName.MajorVersion), GL.GetInteger(GetPName.MinorVersion));

        Logger?.Information("[{0}] OpenGL {1}, GLSL {2}", BackendName, GL.GetString(StringName.Version),
            GL.GetString(StringName.ShadingLanguageVersion));
        Logger?.Information("[{0}] {1} ({2})", BackendName, GL.GetString(StringName.Renderer),
            GL.GetString(StringName.Vendor));

        if (ActualVersion < ContextVersion)
        {
            throw new EngineApiException(BackendName,
                $"needs OpenGL {ContextVersion} but the context is only {ActualVersion}");
        }

        // A core profile has no single extensions string; asking for it is itself an error. They are listed one
        // by one instead.
        var extensionCount = GL.GetInteger(GetPName.NumExtensions);
        for (var i = 0; i < extensionCount; i++)
        {
            _extensions.Add(GL.GetString(StringNameIndexed.Extensions, i));
        }

        if (ActualVersion >= new Version(4, 3) || HasExtension("GL_KHR_debug"))
        {
            _debugCallback = OnDebugMessage;
            GL.DebugMessageCallback(_debugCallback, IntPtr.Zero);
            GL.Enable(EnableCap.DebugOutput);
            GL.Enable(EnableCap.DebugOutputSynchronous);
            IsDebugOutputActive = true;
            Logger?.Debug("[{0}] Driver debug output enabled", BackendName);
        }
        else
        {
            Logger?.Debug("[{0}] No driver debug output on this context; checking glGetError once per pass",
                BackendName);
        }
    }

    public bool HasExtension(string name)
    {
        return _extensions.Contains(name);
    }

    private void OnDebugMessage(DebugSource source, DebugType type, int id, DebugSeverity severity, int length,
        IntPtr message, IntPtr userParam)
    {
        if (severity == DebugSeverity.DebugSeverityNotification)
        {
            return;
        }

        var text = Marshal.PtrToStringAnsi(message, length);

        if (type != DebugType.DebugTypeError)
        {
            Logger?.Debug("[{0}] {1} {2}: {3}", BackendName, severity, type, text);
            return;
        }

        // This runs inside a driver call. An exception thrown here would have to unwind through native frames,
        // which kills the process, so the error is only remembered. The command list throws it once the call
        // has returned.
        Logger?.Error("[{0}] {1} {2}: {3}", BackendName, severity, type, text);
        _pendingDebugError ??= text;
    }

    /// <summary>
    ///     Forgets errors raised by code outside the command lists (the UI renderer, console commands) so they
    ///     are not blamed on the pass that happens to run next.
    /// </summary>
    public void DiscardStaleErrors()
    {
        if (_pendingDebugError != null)
        {
            Logger?.Warning("[{0}] OpenGL error raised outside a command list: {1}", BackendName,
                _pendingDebugError);
            _pendingDebugError = null;
        }

        if (IsDebugOutputActive)
        {
            return;
        }

        // glGetError hands back one queued error per call.
        for (var i = 0; i < 16; i++)
        {
            var error = GL.GetError();
            if (error == ErrorCode.NoError)
            {
                break;
            }

            Logger?.Warning("[{0}] OpenGL error raised outside a command list: {1}", BackendName, error);
        }
    }

    /// <summary>
    ///     Throws if the driver reported an error since the last check.
    /// </summary>
    public void ThrowOnError(string where)
    {
        var message = _pendingDebugError;
        _pendingDebugError = null;

        if (!IsDebugOutputActive)
        {
            var error = GL.GetError();
            if (error != ErrorCode.NoError)
            {
                message ??= error.ToString();

                for (var i = 0; i < 16 && GL.GetError() != ErrorCode.NoError; i++)
                {
                }
            }
        }

        if (message == null)
        {
            return;
        }

        Logger?.Error("[{0}] {1}: {2}", BackendName, where, message);
        throw new EngineApiException(BackendName, $"{where}: {message}");
    }

    #endregion

    #region Resource ownership

    internal void Register(GLResource resource)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _resources.Add(resource);
    }

    internal void Unregister(GLResource resource)
    {
        _resources.Remove(resource);
    }

    /// <summary>
    ///     Releases every resource that is still alive, newest first. Call it while the context still exists.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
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

        foreach (var entry in _framebuffers)
        {
            GL.DeleteFramebuffer(entry.Framebuffer);
        }

        _framebuffers.Clear();
        _disposed = true;
    }

    #endregion

    #region Render targets

    // OpenGL has no "render to this texture" call. Drawing goes to a framebuffer object, a small container that
    // points at the textures to draw into. The contract speaks in texture views, so the device keeps one
    // framebuffer per combination of views it has been asked for and throws it away when one of them dies.
    private sealed class FramebufferEntry
    {
        public GLTextureView[] Colors;
        public GLTextureView Depth;
        public int Framebuffer;
    }

    /// <summary>
    ///     The framebuffer object draws currently go to; 0 is the window.
    /// </summary>
    public int CurrentFramebuffer
    {
        get;
        private set;
    }

    internal GLTextureView[] CurrentColorTargets
    {
        get;
        private set;
    } = [];

    internal GLTextureView CurrentDepthTarget
    {
        get;
        private set;
    }

    /// <summary>
    ///     Height in pixels of whatever is being drawn into. The contract measures rectangles from the top left
    ///     corner and OpenGL from the bottom left, so converting one into the other needs the height.
    /// </summary>
    internal int CurrentTargetHeight
    {
        get
        {
            if (CurrentColorTargets.Length > 0)
            {
                return CurrentColorTargets[0].Height;
            }

            return CurrentDepthTarget?.Height ?? GetWindowFramebufferHeight();
        }
    }

    internal void SetRenderTargets(GLTextureView[] colors, GLTextureView depth)
    {
        var framebuffer = colors.Length == 0 && depth == null ? 0 : GetFramebuffer(colors, depth);

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        CurrentFramebuffer = framebuffer;
        CurrentColorTargets = colors;
        CurrentDepthTarget = depth;
    }

    internal int GetFramebuffer(GLTextureView[] colors, GLTextureView depth)
    {
        foreach (var entry in _framebuffers)
        {
            if (ReferenceEquals(entry.Depth, depth) && entry.Colors.AsSpan().SequenceEqual(colors))
            {
                return entry.Framebuffer;
            }
        }

        foreach (var view in colors)
        {
            view.ThrowIfDisposed();
        }

        depth?.ThrowIfDisposed();

        var framebuffer = CreateFramebuffer(colors, depth);
        _framebuffers.Add(new FramebufferEntry
        {
            Colors = [.. colors],
            Depth = depth,
            Framebuffer = framebuffer
        });

        return framebuffer;
    }

    /// <summary>
    ///     Called when a texture or renderbuffer is released: every framebuffer that points at it is now useless.
    /// </summary>
    internal void ReleaseFramebuffersUsing(GLTextureView view)
    {
        for (var i = _framebuffers.Count - 1; i >= 0; i--)
        {
            var entry = _framebuffers[i];
            if (!ReferenceEquals(entry.Depth, view) && Array.IndexOf(entry.Colors, view) < 0)
            {
                continue;
            }

            _framebuffers.RemoveAt(i);

            if (entry.Framebuffer == CurrentFramebuffer)
            {
                SetRenderTargets([], null);
            }

            GL.DeleteFramebuffer(entry.Framebuffer);
        }
    }

    // Texture names of colour targets whose pixels are stored with colour already multiplied by alpha. The UI
    // renderer only receives a texture name from ImGui, so this is how it learns which blend to use for it.
    private readonly HashSet<int> _premultipliedTextures = [];

    internal void SetPremultiplied(int texture, bool premultiplied)
    {
        if (premultiplied)
        {
            _premultipliedTextures.Add(texture);
        }
        else
        {
            _premultipliedTextures.Remove(texture);
        }
    }

    public bool IsPremultiplied(int texture)
    {
        return _premultipliedTextures.Contains(texture);
    }

    private static unsafe int GetWindowFramebufferHeight()
    {
        var window = GLFW.GetCurrentContext();
        if (window == null)
        {
            return 0;
        }

        GLFW.GetFramebufferSize(window, out _, out var height);
        return height;
    }

    #endregion

    #region Dialect: OpenGL 3.3 "bind to edit"

    // Every method in this region changes an object by binding it first. That is the only way OpenGL 3.3 offers,
    // and it has a cost: binding is itself state, so each of these calls quietly replaces whatever was bound
    // before. The code that draws never relies on a binding surviving; it binds what it needs right before use.

    public virtual int CreateBuffer()
    {
        // glGenBuffers only reserves a number. The buffer object comes into existence the first time that number
        // is bound, and calls that take a buffer by name (attaching it to a buffer texture, for one) fail until
        // then. Binding it here means a buffer returned from this method always exists.
        var buffer = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
        return buffer;
    }

    public virtual void BufferData(int buffer, BufferTarget target, int sizeInBytes, IntPtr data,
        BufferUsageHint usage)
    {
        GL.BindBuffer(target, buffer);
        GL.BufferData(target, sizeInBytes, data, usage);
    }

    public virtual void BufferSubData(int buffer, BufferTarget target, int sizeInBytes, IntPtr data)
    {
        GL.BindBuffer(target, buffer);
        GL.BufferSubData(target, IntPtr.Zero, sizeInBytes, data);
    }

    /// <summary>
    ///     Creates a 2D texture with storage for <paramref name="mipLevels" /> levels and undefined contents.
    /// </summary>
    public virtual int CreateTexture2D(int width, int height, int mipLevels, PixelInternalFormat internalFormat,
        PixelFormat format, PixelType type)
    {
        var texture = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, texture);

        // A null pointer allocates the image without copying anything into it.
        GL.TexImage2D(TextureTarget.Texture2D, 0, internalFormat, width, height, 0, format, type, IntPtr.Zero);

        // Without this the texture claims to have a full mip chain and samples as black until one exists.
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, mipLevels - 1);
        return texture;
    }

    public virtual void TextureSubImage2D(int texture, int width, int height, PixelFormat format, PixelType type,
        IntPtr data)
    {
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, width, height, format, type, data);
    }

    public virtual void GenerateMipmaps(int texture)
    {
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
    }

    public virtual void TextureParameter(int texture, TextureParameterName name, int value)
    {
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.TexParameter(TextureTarget.Texture2D, name, value);
    }

    /// <summary>
    ///     Creates a texture whose texels are the contents of <paramref name="buffer" />, four floats per texel.
    /// </summary>
    public virtual int CreateBufferTexture(int buffer)
    {
        var texture = GL.GenTexture();
        GL.BindTexture(TextureTarget.TextureBuffer, texture);
        GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rgba32f, buffer);
        return texture;
    }

    public virtual void BindTextureUnit(int unit, TextureTarget target, int texture)
    {
        GL.ActiveTexture(TextureUnit.Texture0 + unit);
        GL.BindTexture(target, texture);
    }

    public virtual int CreateRenderbuffer(RenderbufferStorage storage, int width, int height)
    {
        var renderbuffer = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, storage, width, height);
        return renderbuffer;
    }

    protected virtual int CreateFramebuffer(GLTextureView[] colors, GLTextureView depth)
    {
        var framebuffer = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);

        for (var i = 0; i < colors.Length; i++)
        {
            Attach(FramebufferAttachment.ColorAttachment0 + i, colors[i]);
        }

        if (depth != null)
        {
            Attach(depth.HasStencil ? FramebufferAttachment.DepthStencilAttachment
                : FramebufferAttachment.DepthAttachment, depth);
        }

        if (colors.Length == 0)
        {
            GL.DrawBuffer(DrawBufferMode.None);
            GL.ReadBuffer(ReadBufferMode.None);
        }
        else
        {
            GL.DrawBuffers(colors.Length, ColorAttachments(colors.Length));
        }

        var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, CurrentFramebuffer);

        if (status != FramebufferErrorCode.FramebufferComplete)
        {
            GL.DeleteFramebuffer(framebuffer);
            throw new EngineApiException(BackendName, $"render target combination is not usable: {status}");
        }

        return framebuffer;

        static void Attach(FramebufferAttachment attachment, GLTextureView view)
        {
            if (view.IsRenderbuffer)
            {
                GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, attachment,
                    RenderbufferTarget.Renderbuffer, view.Name);
            }
            else
            {
                GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, attachment, TextureTarget.Texture2D,
                    view.Name, 0);
            }
        }
    }

    protected static DrawBuffersEnum[] ColorAttachments(int count)
    {
        var attachments = new DrawBuffersEnum[count];
        for (var i = 0; i < count; i++)
        {
            attachments[i] = DrawBuffersEnum.ColorAttachment0 + i;
        }

        return attachments;
    }

    /// <summary>
    ///     Creates a vertex array object: the record of which buffer feeds which shader input.
    /// </summary>
    public virtual int CreateVertexArray(IReadOnlyList<GLVertexAttribute> attributes)
    {
        // In 3.3 an attribute's format and the buffer it reads from are set by one call, so there is nothing to
        // describe until a buffer is attached.
        return GL.GenVertexArray();
    }

    /// <summary>
    ///     Points every attribute of <paramref name="vertexArray" /> at <paramref name="buffer" />.
    /// </summary>
    public virtual void VertexArrayVertexBuffer(int vertexArray, IReadOnlyList<GLVertexAttribute> attributes,
        int buffer, int stride)
    {
        GL.BindVertexArray(vertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);

        foreach (var attribute in attributes)
        {
            GL.EnableVertexAttribArray(attribute.Index);
            GL.VertexAttribPointer(attribute.Index, attribute.Components,
                (VertexAttribPointerType)attribute.Type, false, stride, attribute.Offset);
        }
    }

    /// <summary>
    ///     Sets the index buffer of <paramref name="vertexArray" />.
    /// </summary>
    public virtual void VertexArrayIndexBuffer(int vertexArray, int buffer)
    {
        // The index buffer binding is stored inside the vertex array that is bound at the time.
        GL.BindVertexArray(vertexArray);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, buffer);
    }

    /// <summary>
    ///     Gives an object a name that shows up in debuggers such as RenderDoc. Needs OpenGL 4.3, so it does
    ///     nothing here.
    /// </summary>
    public virtual void Label(ObjectLabelIdentifier kind, int name, string label)
    {
    }

    #endregion
}
