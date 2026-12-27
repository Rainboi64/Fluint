//
// GLDevice.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Windowing;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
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
///         Like all of OpenGL, a device may only be used on the thread that owns the context.
///     </para>
/// </summary>
public abstract class GLDevice : GraphicsDeviceBase
{
    // The driver keeps a raw function pointer to this delegate, so it must stay reachable for as long as the
    // context lives; a local or a lambda would be collected.
    private DebugProc _debugCallback;

    private readonly HashSet<string> _extensions = [];
    private readonly List<FramebufferEntry> _framebuffers = [];
    private string _pendingDebugError;

    private IWindowSurface _surface;

    protected GLDevice(ModulePacket packet) : base(packet)
    {
        ValidateEveryCommand = Environment.GetEnvironmentVariable("FLUINT_GL_VALIDATE") == "1";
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
    ///     What the macros of <see cref="ShaderText" /> mean to this backend. It comes right after the version line.
    /// </summary>
    public virtual string GlslPrelude => ShaderText.OpenGLPrelude;

    /// <summary>
    ///     macOS only creates core contexts that are also forward compatible, so that flag is always present.
    /// </summary>
    public virtual ContextFlags ContextFlags => ContextFlags.ForwardCompatible;

    public override bool IsTextureOriginBottomLeft => true;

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

    /// <summary>
    ///     Whether an error is thrown at the end of the pass that made it. Everywhere except where asking takes long.
    /// </summary>
    public virtual bool ChecksEveryPass => true;

    /// <summary>
    ///     The device behind the <see cref="IGraphicsDevice" /> the module system handed out, or a clear error when
    ///     OpenGL code is running without an OpenGL backend.
    /// </summary>
    public new static GLDevice From(IGraphicsDevice device)
    {
        return device as GLDevice ?? throw new EngineApiException("OpenGL",
            $"the active graphics device ({device?.BackendName ?? "none"}) is not an OpenGL device");
    }

    #region Context

    public override void ConfigureWindow(NativeWindowSettings settings)
    {
        settings.API = ContextAPI.OpenGL;
        settings.Profile = ContextProfile.Core;
        settings.Flags = ContextFlags;
        settings.APIVersion = ContextVersion;
        settings.DepthBits = 24;
    }

    public override void AttachWindow(NativeWindow window)
    {
        AttachSurface(new DesktopSurface(window));
    }

    /// <summary>
    ///     Checks that the context of the window is new enough and turns on the driver's debug output where it exists.
    /// </summary>
    public override void AttachSurface(IWindowSurface surface)
    {
        _surface = surface;
        surface.MakeCurrent();
        GL.Load(FindFunction);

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

    /// <summary>
    ///     Where a function of OpenGL is, or 0 when there is none with this name.
    /// </summary>
    protected virtual nint FindFunction(string name)
    {
        return GLFW.GetProcAddress(name);
    }

    public override void BeginFrame(Color4 clearColor)
    {
        SetRenderTargets([], null);
        GL.Viewport(0, 0, _surface.FramebufferSize.X, _surface.FramebufferSize.Y);
        GL.Disable(EnableCap.ScissorTest);
        GL.ColorMask(true, true, true, true);
        GL.DepthMask(true);
        GL.ClearColor(clearColor.Red, clearColor.Green, clearColor.Blue, clearColor.Alpha);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);
    }

    /// <summary>
    ///     Counts frames.
    /// </summary>
    public long Frames
    {
        get;
        private set;
    }

    public override IReadback CreateReadback()
    {
        return new GLReadback(this);
    }

    public override void EndFrame()
    {
        Frames++;
        _surface.Present();
    }

    public override void SetVSync(bool enabled)
    {
        _surface.VSync = enabled;
    }

    /// <summary>
    ///     OpenGL returns rows bottom first, and the bottom row of a render target is the one at v = 0, so the order
    ///     already matches the contract.
    /// </summary>
    public override byte[] ReadTexture(TextureView view)
    {
        var glView = (GLTextureView)view;
        glView.ThrowIfDisposed();

        var format = GLFormat.From(glView.Format);
        var pixels = new byte[glView.Width * glView.Height * TextureFormats.BytesPerPixel(glView.Format)];

        GL.PixelStore(PixelStoreParameter.PackAlignment, 1);
        ReadPixels(glView, format, pixels);
        return pixels;
    }

    public override ITexture CreateTexture(in TextureDescription description)
    {
        return new GLTexture(this, description);
    }

    public override IDepthBuffer CreateDepthBuffer(int width, int height, Format format, int samples = 1)
    {
        return new GLRenderbuffer(this, width, height, format, samples);
    }

    public override ICommandList CreateCommandList()
    {
        return new GLCommandList(this);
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
    public override void DiscardStaleErrors()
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
    public override void ThrowOnError(string where)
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

    protected override void DisposeDevice()
    {
        foreach (var entry in _framebuffers)
        {
            GL.DeleteFramebuffer(entry.Framebuffer);
        }

        _framebuffers.Clear();
        foreach (var framebuffer in _averaged.Values)
        {
            GL.DeleteFramebuffer(framebuffer);
        }

        _averaged.Clear();
    }

    #region Render targets

    private readonly Dictionary<GLTextureView, int> _averaged = [];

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

            return CurrentDepthTarget?.Height ?? _surface?.FramebufferSize.Y ?? 0;
        }
    }

    internal void SetRenderTargets(GLTextureView[] colors, GLTextureView depth)
    {
        if (Array.Exists(CurrentColorTargets, view => view.HasSamples) && !CurrentColorTargets.AsSpan().SequenceEqual(colors))
        {
            foreach (var view in CurrentColorTargets)
            {
                Average(view);
            }
        }

        var framebuffer = colors.Length == 0 && depth == null ? 0 : GetFramebuffer(colors, depth);

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        CurrentFramebuffer = framebuffer;
        CurrentColorTargets = colors;
        CurrentDepthTarget = depth;
    }

    /// <summary>
    ///     Copies what was drawn with several samples for every pixel into the texture that others read. Every target
    ///     gets that when drawing into it ends.
    /// </summary>
    internal void Average(GLTextureView view)
    {
        if (!view.HasSamples || view.Owner.IsDisposed)
        {
            return;
        }

        var into = AveragedFramebuffer(view);
        var from = GetFramebuffer([view], null);
        GL.Disable(EnableCap.ScissorTest); // It would hold for the copy too.
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, from);
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, into);
        GL.BlitColors(view.Width, view.Height);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, CurrentFramebuffer);
    }

    /// <summary>The framebuffer of the texture that the samples of a target are averaged into. Samples themselves cannot be read.</summary>
    protected int AveragedFramebuffer(GLTextureView view)
    {
        if (!_averaged.TryGetValue(view, out var framebuffer))
        {
            _averaged.Add(view, framebuffer = GL.GenFramebuffer());
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, view.Name, 0);
        }

        return framebuffer;
    }

    protected internal int GetFramebuffer(GLTextureView[] colors, GLTextureView depth)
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
    protected internal override void ForgetView(BackendTextureView view)
    {
        base.ForgetView(view);
        if (view is GLTextureView gone && _averaged.Remove(gone, out var copy))
        {
            GL.DeleteFramebuffer(copy);
        }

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

    private sealed class DesktopSurface(NativeWindow window) : IWindowSurface
    {
        public Vector2i FramebufferSize => OpenTKConversions.ToFluint(window.FramebufferSize);

        public bool VSync
        {
            set => window.VSync = value ? VSyncMode.On : VSyncMode.Off;
        }

        public void MakeCurrent()
        {
            window.MakeCurrent();
        }

        public void Present()
        {
            window.Context.SwapBuffers();
        }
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
    ///     Fills an index buffer.
    /// </summary>
    public virtual void IndexBufferData(int buffer, int sizeInBytes, IntPtr data, BufferUsageHint usage)
    {
        // Through the array-buffer binding point on purpose: the element-array binding is part of whichever vertex
        // array is bound, and filling a buffer should not rewire someone's vertex array.
        BufferData(buffer, BufferTarget.ArrayBuffer, sizeInBytes, data, usage);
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

    public virtual void TextureSubImage2D(int texture, int firstRow, int width, int height, PixelFormat format, PixelType type,
        IntPtr data)
    {
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, firstRow, width, height, format, type, data);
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
    ///     Creates an array that shaders can index.
    /// </summary>
    public virtual GLStructuredBuffer CreateStructuredBuffer()
    {
        return new GLBufferTexture(this);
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

    public virtual int CreateRenderbuffer(RenderbufferStorage storage, int width, int height, int samples = 1)
    {
        var renderbuffer = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
        if (samples > 1)
        {
            GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, samples, storage, width, height);
        }
        else
        {
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, storage, width, height);
        }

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
            DrawNoColors();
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
                    RenderbufferTarget.Renderbuffer, view.DrawnName);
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
    public virtual int CreateVertexArray(IReadOnlyList<VertexElement> attributes)
    {
        // In 3.3 an attribute's format and the buffer it reads from are set by one call, so there is nothing to
        // describe until a buffer is attached.
        return GL.GenVertexArray();
    }

    /// <summary>
    ///     Points every attribute of <paramref name="vertexArray" /> at <paramref name="buffer" />.
    /// </summary>
    public virtual void VertexArrayVertexBuffer(int vertexArray, IReadOnlyList<VertexElement> attributes,
        int buffer, int stride)
    {
        GL.BindVertexArray(vertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);

        foreach (var attribute in attributes)
        {
            GL.EnableVertexAttribArray(attribute.Location);
            var (type, components, normalized) = GLInputLayout.Describe(attribute.Format);
            GL.VertexAttribPointer(attribute.Location, components, (VertexAttribPointerType)type, normalized, stride,
                attribute.Offset);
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
    ///     Draws triangles or lines by index. <paramref name="baseVertex" /> is added to every index.
    /// </summary>
    public virtual void DrawElements(PrimitiveType type, int count, DrawElementsType indexType, IntPtr offset, int baseVertex)
    {
        GL.DrawElementsBaseVertex(type, count, indexType, offset, baseVertex);
    }

    /// <summary>
    ///     Whether triangles are filled, or drawn as their edges.
    /// </summary>
    public virtual void SetFillMode(FillMode mode)
    {
        GL.PolygonMode(TriangleFace.FrontAndBack, mode == FillMode.Wireframe ? PolygonMode.Line : PolygonMode.Fill);
    }

    /// <summary>
    ///     A switch that not every kind of OpenGL has. One that is missing stays as it is.
    /// </summary>
    public virtual void SetOptional(EnableCap capability, bool enabled)
    {
        GLState.Set(capability, enabled);
    }

    /// <summary>
    ///     Sets the depth that a clear writes.
    /// </summary>
    public virtual void ClearDepthValue(float depth)
    {
        // The cast matters: with a float argument the binding picks glClearDepthf, which is OpenGL 4.1.
        GL.ClearDepth((double)depth);
    }

    /// <summary>
    ///     Copies the first level of a texture back, tightly packed.
    /// </summary>
    protected virtual void ReadPixels(GLTextureView view, in GLFormat format, byte[] pixels)
    {
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, view.Name);
        GL.GetTexImage(TextureTarget.Texture2D, 0, format.PixelFormat, format.PixelType, pixels);
        GL.BindTexture(TextureTarget.Texture2D, 0);
    }

    /// <summary>
    ///     Says that the framebuffer that is bound has no colours.
    /// </summary>
    protected virtual void DrawNoColors()
    {
        GL.DrawBuffer(DrawBufferMode.None);
        GL.ReadBuffer(ReadBufferMode.None);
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
