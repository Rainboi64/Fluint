//
// BrowserWindowProvider.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Diagnostics;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Windowing;
using Fluint.Layer.Input;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;

namespace Fluint.Windowing.Browser;

/// <summary>
///     The canvas of a page as the window of Fluint. The page owns the loop and calls once per frame, so nothing here may wait.
/// </summary>
public sealed class BrowserWindowProvider : IWindowProvider, IWindowSurface
{
    // A frame of a usual screen takes 16.7 ms. What the picture leaves of this is for work beside it, and a little in any case.
    // While the person does nothing it gets more: half as many pictures are enough then, and what they wait for is there sooner.
    private static readonly TimeSpan Frames = TimeSpan.FromMilliseconds(13), Least = TimeSpan.FromMilliseconds(3), Quiet = TimeSpan.FromMilliseconds(20);

    // As much as on a Mac outside of a browser.
    private const float NotchesPerPoint = 0.1f;

    private readonly GraphicsDeviceBase _device;
    private readonly IJobManager _jobs;
    private readonly ILogger _logger;
    private readonly IMainThreadPump? _pump;
    private readonly IGuiInstanceManager? _windows;
    private readonly IInputScript? _script;
    private readonly Slices? _slices;
    private Vector2i _pixels;
    private double _last = -1;
    private string _title = "";

    public BrowserWindowProvider(ModulePacket packet, ILogger logger, IJobManager jobs, IMainThreadDispatcher dispatcher, IBackground background, IGuiInstanceManager? windows = null, IInputScript? script = null)
    {
        (_logger, _jobs, Dispatcher, _slices, _windows, _script) = (logger, jobs, dispatcher, background as Slices, windows, script);
        _pump = dispatcher.IsBound ? null : dispatcher.BindToCurrentThread(exception => _logger.Error(exception, "[{0}] An action queued for the main thread failed", "Page"));
        FitCanvas();
        _device = GraphicsDeviceBase.From(packet.GetSingleton<IGraphicsDevice>());
        _device.AttachSurface(this);
    }

    public IWindow? Client
    {
        get;
        private set;
    }

    public IntPtr NativeWindowHandle => IntPtr.Zero;

    public string WindowTitle
    {
        get => _title;
        set => Page.SetTitle(_title = value);
    }

    /// <summary>A page always waits for the screen.</summary>
    public bool WindowVSync
    {
        get => true;
        set
        {
        }
    }

    bool IWindowSurface.VSync
    {
        set
        {
        }
    }

    /// <summary>In points. The page decides about it.</summary>
    public Vector2i WindowSize
    {
        get => new(Page.Width(), Page.Height());
        set
        {
        }
    }

    public Vector2i WindowLocation
    {
        get => default;
        set
        {
        }
    }

    public Vector2i ScreenSize => new(Page.ScreenWidth(), Page.ScreenHeight());

    public Vector2 ScaleRate => new((float)Page.Scale(), (float)Page.Scale());

    public Vector2i FramebufferSize => _pixels;

    public IMainThreadDispatcher Dispatcher
    {
        get;
    }

    /// <summary>What the page has heard, for <see cref="PageInput" /> and <see cref="PageGestures" />.</summary>
    internal PageEvents Events
    {
        get;
    } = new();

    /// <summary>A browser asks for it, may refuse it, and lets go when the person presses Esc. That arrives here as the key Esc.</summary>
    public bool IsPointerHeld
    {
        get;
        set
        {
            field = value;
            Page.HoldPointer(value);
        }
    }

    /// <summary>A browser tells what is on it only when the person pastes. So this is what was copied or pasted here last.</summary>
    public string Clipboard
    {
        get => Page.Pasted();
        set => Page.Copy(value);
    }

    // A page cannot move the pointer.
    public void SetMouseLocation(Vector2 location)
    {
    }

    public void Adopt(IWindow window)
    {
        Client = window;
        window.SetProvider(this);
        _windows?.Adopt(window);
    }

    /// <summary>Returns at once: the page calls <see cref="Frame" /> from now on.</summary>
    public void Start()
    {
        Client!.OnStart();
        _jobs.Invoke(JobSchedule.WindowReady, new JobArgs(Client));
        Client.OnLoad();
        TellSize();
        Page.Start(TryFrame);
    }

    public void Close()
    {
        Page.Stop();
        _jobs.Invoke(JobSchedule.WindowDisposing, new JobArgs(Client));
        _pump?.Dispose();
    }

    // There is one context, and the page shows what was drawn when the frame is over.
    void IWindowSurface.MakeCurrent()
    {
    }

    void IWindowSurface.Present()
    {
    }

    // The browser only knows that something went wrong, and not where.
    private void TryFrame(double milliseconds)
    {
        try
        {
            Frame(milliseconds);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "[{0}] Fluint stops here", "Page");
            throw;
        }
    }

    private void Frame(double milliseconds)
    {
        var time = _last < 0 ? 0 : (milliseconds - _last) / 1000;
        _last = milliseconds;
        var began = Stopwatch.GetTimestamp();
        Events.Add(Page.TakeEvents());
        Events.Next();
        if (Events.HasPressed)
        {
            _script?.TryRelease();
        }

        _script?.NextFrame();
        if (FitCanvas())
        {
            TellSize();
        }

        _jobs.Invoke(JobSchedule.WindowUpdate, new JobArgs(Client));
        _pump?.RunPending();
        // Two fingers scroll a panel as a wheel does. The views ask for the fingers themselves.
        var played = _script?.Current;
        var wheel = played?.Scroll ?? Events.Wheel + (Events.Fingers.PanDelta * NotchesPerPoint);
        if (wheel != Vector2.Zero)
        {
            Client!.OnMouseWheelMoved(wheel);
        }

        foreach (var letter in played?.Text ?? Events.Text)
        {
            Client!.OnTextReceived(letter, letter.ToString());
        }

        Client!.OnUpdate(time);
        Page.AskBeforeLeaving(Client.AsksBeforeClosing);

        _device.BeginFrame(new Color(12, 12, 12, 255));
        _jobs.Invoke(JobSchedule.WindowRender, new JobArgs(Client));
        Client.OnRender(time);
        _device.EndFrame();
        var left = Frames - Stopwatch.GetElapsedTime(began);
        var least = Events.IsQuiet ? Quiet : Least;
        _slices?.Run(left > least ? left : least);
    }

    // A window knows its scale only from here, so it has to hear it once also when nothing changes.
    private void TellSize()
    {
        _jobs.Invoke(JobSchedule.WindowResize, new JobArgs(Client));
        Client!.OnResize(_pixels.X, _pixels.Y, ScaleRate);
    }

    private bool FitCanvas()
    {
        var scale = Page.Scale();
        var pixels = new Vector2i(Math.Max((int)Math.Round(Page.Width() * scale), 1), Math.Max((int)Math.Round(Page.Height() * scale), 1));
        if (pixels.X == _pixels.X && pixels.Y == _pixels.Y)
        {
            return false;
        }

        _pixels = pixels;
        Page.Resize(pixels.X, pixels.Y);
        return true;
    }
}
