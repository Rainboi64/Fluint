//
// GLWindowProvider.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Runtime.InteropServices;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Vector2 = Fluint.Layer.Mathematics.Vector2;
using Vector2i = OpenTK.Mathematics.Vector2i;

namespace Fluint.Graphics.API.GLCommon.Windowing;

public class GlWindowProvider : GameWindow, IWindowProvider
{
    private readonly IConfigurationManager _configurationManager;
    private readonly IJobManager _jobManager;
    private readonly ILogger _logger;

    private readonly ModulePacket _packet;

    // Null when another loop already owns the main thread; that loop drains the queue.
    private readonly IMainThreadPump _pump;

    // What the last setter asked for. The native window can only be changed on the main thread, so a set
    // from another thread is applied a frame later; reading these back never returns a stale value.
    private volatile string _title;
    private volatile bool _vSync;

    public GlWindowProvider(ModulePacket packet, ILogger logger, IJobManager jobManager,
        IConfigurationManager configurationManager, IMainThreadDispatcher dispatcher) :
        base(new GameWindowSettings(), CreateSettings(packet))
    {

        _packet = packet;
        _jobManager = jobManager;
        _logger = logger;
        _configurationManager = configurationManager;

        VSync = VSyncMode.On;
        _vSync = true;
        _title = Title;

        // GLFW requires the window to be created on the thread that runs its loop, so the thread
        // constructing the provider is the main thread.
        Dispatcher = dispatcher;
        _pump = dispatcher.IsBound ? null : dispatcher.BindToCurrentThread(OnQueuedActionFailed);
    }

    /// <summary>
    ///     The context version is not a user setting: each backend knows which OpenGL version its calls need, so
    ///     the window asks the active device.
    /// </summary>
    private static NativeWindowSettings CreateSettings(ModulePacket packet)
    {
        var device = GLDevice.From(packet.GetSingleton<IGraphicsDevice>());

        return new NativeWindowSettings
        {
            Profile = ContextProfile.Core,
            Flags = device.ContextFlags,
            APIVersion = device.ContextVersion,
            ClientSize = new Vector2i(800, 600),
            NumberOfSamples = 0,
            DepthBits = 24
        };
    }

    public IWindow Client
    {
        get;
        private set;
    }

    public void SetMouseLocation(Vector2 location)
    {
        MousePosition = GLExtensions.Vector2(location);
    }

    public string WindowTitle
    {
        get => _title;
        set
        {
            _title = value;
            ApplyOnMainThread(() => Title = _title);
        }
    }

    public bool WindowVSync
    {
        get => _vSync;
        set
        {
            _vSync = value;
            ApplyOnMainThread(() => VSync = _vSync ? VSyncMode.On : VSyncMode.Off);
        }
    }

    public Layer.Mathematics.Vector2i WindowSize
    {
        get => GLExtensions.Vector2I(ClientSize);
        set => ClientSize = GLExtensions.Vector2I(value);
    }

    public Layer.Mathematics.Vector2i WindowLocation
    {
        get => GLExtensions.Vector2I(ClientLocation);
        set => ClientLocation = GLExtensions.Vector2I(value);
    }

    public Layer.Mathematics.Vector2i ScreenSize
    {
        get
        {
            var videoMode = CurrentMonitor.CurrentVideoMode;
            return new Layer.Mathematics.Vector2i(videoMode.Width, videoMode.Height);
        }
    }

    public Vector2 ScaleRate
    {
        get;
        private set;
    }

    public IMainThreadDispatcher Dispatcher
    {
        get;
    }



    public unsafe IntPtr NativeWindowHandle
    {
        get
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return IntPtr.Zero;
            return (IntPtr)GLFW.GetCocoaWindow(WindowPtr);
        }
    }

    public void Start()
    {
        Client.OnStart();

        try
        {
            Run();
        }
        finally
        {
            // The loop is over: release the thread so callers still waiting on queued work are cancelled
            // instead of waiting forever.
            _pump?.Dispose();
        }
    }

    public void Adopt(IWindow window)
    {
        var instanceManager = _packet.GetSingleton<IGuiInstanceManager>();

        Client = window;
        Client.SetProvider(this);

        instanceManager.Adopt(Client);
        _logger.Verbose("[{1}] Adopted Client {0}", "OpenTK Window", Client.Title);
    }

    protected override unsafe void OnLoad()
    {
        var config = _configurationManager.Get<WindowConfiguration>();

        GLFW.SetInputMode(WindowPtr, StickyAttributes.StickyMouseButtons, true);
        
        ClientSize = GLExtensions.Vector2I(config.WindowSize);
        WindowBorder = config.Resizable ? WindowBorder.Resizable : WindowBorder.Fixed;

        UpdateFrequency = config.FrameLimit;

        _logger.Debug("[{0}] Loaded", "OpenTK Window");

        _jobManager.Invoke(JobSchedule.WindowReady, new JobArgs(Client));

        Client.OnLoad();

        base.OnLoad();
    }

    protected override void OnUnload()
    {
        // The context is still current here, which is what releasing GPU resources needs.
        _jobManager.Invoke(JobSchedule.WindowDisposing, new JobArgs(Client));
        base.OnUnload();
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        _jobManager.Invoke(JobSchedule.WindowUpdate, new JobArgs(Client));
        _pump?.RunPending();

        Client.OnUpdate(args.Time);

        base.OnUpdateFrame(args);
    }

    protected override unsafe void OnRenderFrame(FrameEventArgs args)
    {
        GLFW.GetFramebufferSize(this.WindowPtr, out var width, out var height);

        ScaleRate = new Vector2((float)WindowSize.X / width, (float)WindowSize.Y / height);

        GL.Viewport(0, 0, width, height);

        GL.ClearColor(GLExtensions.Color4(new Color(12, 12, 12, 255)));
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);

        _jobManager.Invoke(JobSchedule.WindowRender, new JobArgs(Client));
        Client.OnRender(args.Time);

        SwapBuffers();

        base.OnRenderFrame(args);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _jobManager.Invoke(JobSchedule.WindowMouseScroll, new JobArgs(e.OffsetY));
        Client.OnMouseWheelMoved(GLExtensions.Vector2(e.Offset));

        _logger.Debug("[{0}] Scrolled Delta: {1}", "OpenTK Window", e.Offset);

        base.OnMouseWheel(e);
    }

    protected override unsafe void OnResize(ResizeEventArgs e)
    {
        GLFW.GetFramebufferSize(this.WindowPtr, out var width, out var height);
        ScaleRate = new Vector2((float)width / WindowSize.X, (float)height / WindowSize.Y);

        GL.Viewport(0, 0, width, height);

        _logger.Debug("[{0}] Resized to ({1}, {2})", "OpenTK Window", e.Width, e.Height);

        _jobManager.Invoke(JobSchedule.WindowResize, new JobArgs(Client));
        Client.OnResize(width, height, ScaleRate);

        base.OnResize(e);
    }

    // The posted action reads the field instead of capturing the value, so when several sets are queued the
    // native window always ends up with the latest one.
    private void ApplyOnMainThread(Action apply)
    {
        if (Dispatcher.IsMainThread)
        {
            apply();
        }
        else
        {
            Dispatcher.Post(apply);
        }
    }

    private void OnQueuedActionFailed(Exception exception)
    {
        _logger.Error(exception, "[{0}] An action queued for the main thread failed", "OpenTK Window");
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        _jobManager.Invoke(JobSchedule.WindowEnterText, new JobArgs([e.Unicode], Client));
        Client.OnTextReceived(e.Unicode, e.AsString);

        _logger.Debug("[{0}] Text Input: {1}", "OpenTK Window", e.AsString);

        base.OnTextInput(e);
    }
}
