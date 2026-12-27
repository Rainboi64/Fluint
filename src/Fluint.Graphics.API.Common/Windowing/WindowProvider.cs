//
// WindowProvider.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Jobs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Vector2 = Fluint.Layer.Mathematics.Vector2;
using Vector2i = OpenTK.Mathematics.Vector2i;

namespace Fluint.Graphics.API.Common.Windowing;

/// <summary>
///     The editor window, for every backend. It runs the loop and passes input on; everything that involves a
///     graphics API is asked of the device: what kind of window it needs, the image to draw a frame into, and
///     showing that image.
/// </summary>
public class WindowProvider : GameWindow, IWindowProvider
{
    private readonly IConfigurationManager _configurationManager;
    private readonly GraphicsDeviceBase _device;
    private readonly IInputScript _inputScript;
    private readonly IJobManager _jobManager;
    private readonly ILogger _logger;

    private readonly ModulePacket _packet;

    // Null when another loop already owns the main thread; that loop drains the queue.
    private readonly IMainThreadPump _pump;

    // What the last setter asked for. The native window can only be changed on the main thread, so a set
    // from another thread is applied a frame later; reading these back never returns a stale value.
    private volatile string _title;
    private volatile bool _vSync;

    public WindowProvider(ModulePacket packet, ILogger logger, IJobManager jobManager,
        IConfigurationManager configurationManager, IMainThreadDispatcher dispatcher, IInputScript inputScript) :
        base(new GameWindowSettings(), CreateSettings(packet, inputScript))
    {

        _packet = packet;
        _jobManager = jobManager;
        _inputScript = inputScript;
        _logger = logger;
        _configurationManager = configurationManager;


        // The device starts as soon as there is a window: the layout creates textures before the loop runs.
        _device = GraphicsDeviceBase.From(packet.GetSingleton<IGraphicsDevice>());
        _device.AttachWindow(this);
        _device.SetVSync(true);
        _vSync = true;
        _title = Title;

        // GLFW requires the window to be created on the thread that runs its loop, so the thread
        // constructing the provider is the main thread.
        Dispatcher = dispatcher;
        _pump = dispatcher.IsBound ? null : dispatcher.BindToCurrentThread(OnQueuedActionFailed);
    }

    private static NativeWindowSettings CreateSettings(ModulePacket packet, IInputScript inputScript)
    {
        var settings = new NativeWindowSettings
        {
            ClientSize = new Vector2i(800, 600),
            NumberOfSamples = 0,
            // A test must not take the keyboard away from the person who works in another window.
            StartFocused = !inputScript.IsEnabled
        };

        GraphicsDeviceBase.From(packet.GetSingleton<IGraphicsDevice>()).ConfigureWindow(settings);
        return settings;
    }

    public IWindow Client
    {
        get;
        private set;
    }

    public bool IsPointerHeld
    {
        get => CursorState == CursorState.Grabbed;
        set => CursorState = value ? CursorState.Grabbed : CursorState.Normal;
    }

    public void SetMouseLocation(Vector2 location)
    {
        MousePosition = OpenTKConversions.ToOpenTK(location);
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
            ApplyOnMainThread(() => _device.SetVSync(_vSync));
        }
    }

    public Layer.Mathematics.Vector2i WindowSize
    {
        get => OpenTKConversions.ToFluint(ClientSize);
        set => ClientSize = OpenTKConversions.ToOpenTK(value);
    }

    public string Clipboard
    {
        get => ClipboardString ?? "";
        set => ClipboardString = value;
    }

    public Layer.Mathematics.Vector2i WindowLocation
    {
        get => OpenTKConversions.ToFluint(ClientLocation);
        set => ClientLocation = OpenTKConversions.ToOpenTK(value);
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
        
        ClientSize = OpenTKConversions.ToOpenTK(config.WindowSize);
        WindowBorder = config.Resizable ? WindowBorder.Resizable : WindowBorder.Fixed;

        WindowVSync = config.VSync;
        UpdateFrequency = Math.Max(config.MaximumFramesPerSecond, 0);

        _logger.Debug("[{0}] Loaded", "OpenTK Window");

        LearnKeyboard();
        _jobManager.Invoke(JobSchedule.WindowReady, new JobArgs(Client));

        Client.OnLoad();

        base.OnLoad();
    }

    protected override void OnUnload()
    {
        // The window still exists here, which is what releasing GPU resources needs.
        _jobManager.Invoke(JobSchedule.WindowDisposing, new JobArgs(Client));
        base.OnUnload();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Client is { AsksBeforeClosing: true })
        {
            Client.IsCloseRequested = true;
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        PlayInputScript();
        _jobManager.Invoke(JobSchedule.WindowUpdate, new JobArgs(Client));
        _pump?.RunPending();

        Client.OnUpdate(args.Time);

        base.OnUpdateFrame(args);
    }

    // Mouse and keys are read from the script by the input manager; the wheel and typed text come as events.
    private void PlayInputScript()
    {
        _inputScript.NextFrame();
        if (_inputScript.Current is not { } frame)
        {
            return;
        }

        if (frame.Scroll != Vector2.Zero)
        {
            Client.OnMouseWheelMoved(frame.Scroll);
        }

        foreach (var character in frame.Text)
        {
            Client.OnTextReceived(character, character.ToString());
        }
    }

    protected override unsafe void OnRenderFrame(FrameEventArgs args)
    {
        GLFW.GetFramebufferSize(this.WindowPtr, out var width, out var height);

        ScaleRate = new Vector2((float)WindowSize.X / width, (float)WindowSize.Y / height);

        _device.BeginFrame(new Color(12, 12, 12, 255));

        _jobManager.Invoke(JobSchedule.WindowRender, new JobArgs(Client));
        Client.OnRender(args.Time);

        _device.EndFrame();

        base.OnRenderFrame(args);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        _inputScript.TryRelease();
        base.OnMouseDown(e);
    }

    // Nobody tells when the person changes to another keyboard, and it only matters to somebody who presses keys or comes back to the window.
    private static void LearnKeyboard()
    {
        KeyNames.Learn(key => GLFW.GetKeyName((Keys)key, 0));
    }

    protected override void OnFocusedChanged(FocusedChangedEventArgs e)
    {
        if (e.IsFocused)
        {
            LearnKeyboard();
        }

        base.OnFocusedChanged(e);
    }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        if (!e.IsRepeat)
        {
            LearnKeyboard();
        }

        _inputScript.TryRelease();
        base.OnKeyDown(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_inputScript.Current != null)
        {
            return;
        }

        _jobManager.Invoke(JobSchedule.WindowMouseScroll, new JobArgs(e.OffsetY));
        Client.OnMouseWheelMoved(OpenTKConversions.ToFluint(e.Offset));

        _logger.Debug("[{0}] Scrolled Delta: {1}", "OpenTK Window", e.Offset);

        base.OnMouseWheel(e);
    }

    protected override unsafe void OnResize(ResizeEventArgs e)
    {
        GLFW.GetFramebufferSize(this.WindowPtr, out var width, out var height);
        ScaleRate = new Vector2((float)width / WindowSize.X, (float)height / WindowSize.Y);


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
        if (!_inputScript.TryRelease())
        {
            return;
        }

        _jobManager.Invoke(JobSchedule.WindowEnterText, new JobArgs([e.Unicode], Client));
        Client.OnTextReceived(e.Unicode, e.AsString);

        _logger.Debug("[{0}] Text Input: {1}", "OpenTK Window", e.AsString);

        base.OnTextInput(e);
    }
}
