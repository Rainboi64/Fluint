using System;
using System.Collections.Generic;
using Fluint.Editor.Base.Tools;
using Fluint.Graphics.Base;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;
using Fluint.Layer.UI;

namespace Fluint.Implementation.Geometry.Tests.Support;

/// <summary>
///     A viewport with no window and no renderer: a real camera, scripted input, and a real tool manager.
///     <see cref="Step" /> is one frame.
/// </summary>
public sealed class FakeViewport : IViewportContext
{
    public const double FrameTime = 1.0 / 60.0;

    private readonly Dictionary<Type, IState> _state = [];

    public FakeViewport(IBindingsManager bindings = null)
    {
        Input = new ScriptedInput();
        BindingsManager = bindings;
        if (bindings is not null)
        {
            bindings.InputManager = Input;
        }

        Viewport = new Viewport(0, 0, 800, 600, 0.1f, 100f);
        Camera = new Camera
        {
            Viewport = Viewport,
            ProjectionMode = ProjectionMode.Prespective,
            Position = new Vector3(0f, 0f, 10f),
            Zoom = 1f
        };
        Camera.Fov = 60f;
        Camera.UpdateVectors();
    }

    public ScriptedInput Input
    {
        get;
    }

    public ICamera Camera
    {
        get;
    }

    public IInputManager InputManager => Input;

    public IGestureManager GestureManager
    {
        get;
    } = new NoGestures();

    public IBindingsManager BindingsManager
    {
        get;
    }

    public Viewport Viewport
    {
        get;
    }

    public Grid Grid
    {
        get;
    } = new(new Vector2(1f, 1f), new Vector2i(10, 10));

    public Vector2i Location
    {
        get;
        set;
    }

    public UIContext UIContext
    {
        get;
        set;
    } = new(null, null);

    public bool Focused
    {
        get;
        set;
    } = true;

    public bool Hovered
    {
        get;
        set;
    } = true;

    public IToolManager Tools
    {
        get;
        private set;
    }

    public event EventHandler<TickEventArgs> OnTick
    {
        add { }
        remove { }
    }

    /// <summary>Creates the tool manager around <paramref name="tools" /> and activates <paramref name="initial" />.</summary>
    public ToolManager StartTools(IEnumerable<ITool> tools, ITool initial)
    {
        var manager = new ToolManager(this, tools);
        Tools = manager;
        manager.Start(initial);
        return manager;
    }

    /// <summary>Runs one frame: routes the current input through the tools, then moves time forward.</summary>
    public void Step(int frames = 1)
    {
        for (var i = 0; i < frames; i++)
        {
            Tools.Tick(FrameTime);
            Input.NextFrame();
        }
    }

    /// <summary>Puts the mouse where a world-space point is drawn, as a real mouse would report it (in window pixels).</summary>
    public void PointAt(Vector3 world)
    {
        var local = Fluint.Editor.Base.Viewport.ViewportPicking.WorldToPointer(this, world);
        Input.MouseLocation = local + new Vector2(Location.X, Location.Y);
    }

    public void Start()
    {
    }

    public void Update()
    {
    }

    public void Resize(Viewport viewport)
    {
    }

    public void AttachRenderer(IViewportRenderer renderer)
    {
    }

    public void AddState<T>(T state) where T : IState => _state[typeof(T)] = state;
    public T GetState<T>() where T : IState => (T)_state[typeof(T)];
    public void RemoveState<T>() where T : IState => _state.Remove(typeof(T));
    public bool HasState(Type type) => _state.ContainsKey(type);

    private sealed class NoGestures : IGestureManager
    {
        public GestureSnapshot Snapshot => default;

        public void Load(IWindowProvider provider)
        {
        }

        public void Update()
        {
        }
    }
}
