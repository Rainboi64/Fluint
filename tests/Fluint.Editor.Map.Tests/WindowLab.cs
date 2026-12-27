//
// WindowLab.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Text.Json;
using Fluint.Commander;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Ui;
using Fluint.Graphics.API.Common;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer;
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;
using Fluint.Levels.Tests;
using Fluint.UI.Base.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>
///     The whole editor window in real ImGui frames, with its real panels and docking, but without a window and a graphics card.
///     The mouse and the keyboard go to ImGui and to the editor, like in the program.
/// </summary>
internal sealed class WindowLab : IDisposable
{
    private readonly IntPtr _context = ImGui.CreateContext();
    private readonly TestHost _host;
    private readonly ScriptedInput _input = new();
    private readonly ModulePacket _packet;
    private readonly MapEditorScreen _screen;
    private readonly IWindow _window;

    /// <param name="approvals">Questions to the person, or null for none.</param>
    /// <param name="states">What was stored when Fluint was open the last time, or null to keep nothing.</param>
    /// <param name="folder">The project, or null for a new one.</param>
    /// <param name="commander">Whether the module with the Commander is there. The editor works without it.</param>
    /// <param name="workspace">Where the panels are, or null for the last one. A new person starts with the views only.</param>
    /// <param name="bindings">The keys of the person, or null for the usual ones.</param>
    /// <param name="kept">Where unsaved work is kept, or null for nowhere.</param>
    /// <param name="more">Modules that only this test has.</param>
    public WindowLab(IApprovalRequests? approvals = null, IStateStore? states = null, string? folder = null, bool commander = false, string? workspace = "map", IBindingsManager? bindings = null,
        IKeptFiles? kept = null, params Type[] more)
    {
        _host = new TestHost(workspace: new LevelWorkspace(folder ?? Directory.CreateTempSubdirectory("fluint-map-").FullName));
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigWindowsMoveFromTitleBarOnly = true;
        io.DisplaySize = new Vector2(1600, 900);
        io.DeltaTime = 1 / 60f;
        io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out _, out _);

        var modules = _host.Modules;
        modules.AddInstance(new ThemeTests.FakeGraphics().Factory);
        modules.AddInstance(ThemeTests.Idle.Of<IGraphicsDevice>(_ => null));
        modules.AddInstance(DispatchProxy.Create<ITheme, DefaultTheme>());
        modules.AddInstance(DispatchProxy.Create<ILocalizationManager, Translation>());
        if (approvals != null)
        {
            modules.AddInstance(approvals);
        }

        if (kept != null)
        {
            modules.AddInstance(kept);
        }

        if (bindings != null)
        {
            modules.AddInstance(bindings);
        }

        if (states != null)
        {
            modules.AddInstance(ThemeTests.Idle.Of<IApplicationStorage>(type => type == typeof(IStateStore) ? states : null));
        }

        foreach (var type in typeof(MapWindow).Assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IModule).IsAssignableFrom(type) && !type.IsDefined(typeof(NotAModuleAttribute), false))
                     .Append(typeof(PanelHost)).Append(typeof(PanelLayout)).Append(typeof(ImageReader)).Append(typeof(PanelOverlays)).Append(typeof(Wheel)).Append(typeof(KeyMap)).Concat(more).Append(typeof(DrawingOpener)).Append(typeof(ChatStandIn))
                     .Concat(typeof(PanelLayout).Assembly.GetTypes().Where(type => !type.IsAbstract && type.Name.EndsWith("Command") && type.Namespace == typeof(PanelLayout).Namespace))
                     .Concat(commander ? typeof(Finder).Assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IModule).IsAssignableFrom(type)) : []))
        {
            Assert.True(modules.AddModule(type));
        }

        if (modules.Registrations.All(registration => registration.Abstraction != typeof(ILogger)))
        {
            modules.AddInstance(ThemeTests.Idle.Of<ILogger>(_ => null));
        }

        _packet = modules.GenerateModulePacket(null);
        Layout = _packet.GetSingleton<IPanelLayout>();
        Panels = _packet.GetSingleton<IPanelHost>();
        if (workspace != null)
        {
            Layout.Switch(workspace, "You");
        }

        var ui = ThemeTests.Idle.Of<IUILayer>(_ => null);
        _window = ThemeTests.Idle.Of<IWindow>(type => type == typeof(IInputManager) ? _input : type == typeof(IUILayer) ? ui : null);
        _screen = _packet.GetInstances().OfType<MapEditorScreen>().Single();
        _screen.Open(_window);
        Frame(6);
        // A panel that fails shows its problem instead of ending the program, which would hide a mistake in a test.
        Assert.All(Panels.Panels, panel => Assert.Null(panel.Problem));
    }

    public IPanelLayout Layout { get; }

    public IPanelHost Panels { get; }

    public MapWindow Window => _screen.Map!;

    public MapController Map => Window.Controller;

    public ScriptedInput Input => _input;

    public ModulePacket Packet => _packet;

    public LevelWorkspace Workspace => _host.Workspace;

    public IVirtualFileSystem Project => _packet.GetSingleton<IVirtualFileSystem>();

    /// <summary>What an agent gets when it calls a command.</summary>
    public CommandResult Ask(string command, object arguments)
    {
        return _packet.GetSingleton<ICommandGateway>().Invoke(CommandCaller.Agent("claude", "1"), command, JsonSerializer.SerializeToElement(arguments));
    }

    /// <summary>Until it is disposed, everything runs as if a command of this caller did it.</summary>
    public IDisposable As(CommandCaller caller)
    {
        var gateway = _packet.GetSingleton<ICommandGateway>();
        return CommandContext.Enter(new CommandContext(caller, (name, tokens) => gateway.Invoke(caller, name, tokens),
            (name, arguments) => gateway.Invoke(caller, name, arguments)));
    }

    /// <summary>What happens when the module of the editor is replaced while the program runs: another window, with the same layout and state.</summary>
    public void Reopen(int frames = 6)
    {
        _screen.Dispose();
        _screen.Open(_window);
        Frame(frames);
    }

    public ILevelDocuments Documents => _host.Documents;

    public void Dispose()
    {
        _packet.Dispose();
        ImGui.DestroyContext(_context);
        _host.Dispose();
    }

    public void Frame(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            ImGui.NewFrame();
            _screen.Draw();
            ImGui.Render();
            _input.NextFrame();
        }
    }

    public void Move(Vector2 at)
    {
        ImGui.GetIO().AddMousePosEvent(at.X, at.Y);
        _input.MouseLocation = new Layer.Mathematics.Vector2(at.X, at.Y);
        Frame(2);
    }

    public void Down(MouseButton button = MouseButton.Left)
    {
        ImGui.GetIO().AddMouseButtonEvent(button == MouseButton.Right ? 1 : 0, true);
        _input.Press(button);
        Frame(2);
    }

    public void Up(MouseButton button = MouseButton.Left)
    {
        ImGui.GetIO().AddMouseButtonEvent(button == MouseButton.Right ? 1 : 0, false);
        _input.Release(button);
        Frame(6);
    }

    public void RightClick(Vector2 at)
    {
        Move(at);
        Down(MouseButton.Right);
        Up(MouseButton.Right);
    }

    public void DoubleClick(Vector2 at)
    {
        Move(at);
        Down();
        Up();
        Down();
        Up();
        Frame(30);
    }

    public void Click(Vector2 at)
    {
        Move(at);
        Down();
        Up();
        Frame(30); // So that the next one is not a double click.
    }

    public void Drag(Vector2 from, params Vector2[] stops)
    {
        Move(from);
        Down();
        foreach (var to in stops)
        {
            for (var i = 1; i <= 10; i++)
            {
                Move(Vector2.Lerp(from, to, i / 10f));
            }

            from = to;
        }

        Up();
        Frame(20);
    }

    public void Press(Key key, ImGuiKey same)
    {
        ImGui.GetIO().AddKeyEvent(same, true);
        _input.Press(key);
        Frame();
        ImGui.GetIO().AddKeyEvent(same, false);
        _input.Release(key);
        Frame(2);
    }

    /// <summary>A point of the world in a view, in window points.</summary>
    public Vector2 On(LevelView view, Layer.Mathematics.Vector3 world)
    {
        return On(view.Id(), world);
    }

    public Vector2 On(string view, Layer.Mathematics.Vector3 world)
    {
        var at = Map.State.Panes[view].Position + Map.ViewOf(view)!.ToScreen(world);
        return new Vector2(at.X, at.Y);
    }

    /// <summary>Moves the mouse down a line until something is true, and says where that was.</summary>
    public Vector2 Find(float x, float from, float to, Func<bool> isThere)
    {
        for (var y = from; y < to; y += 3)
        {
            Move(new Vector2(x, y));
            if (isThere())
            {
                return new Vector2(x, y);
            }
        }

        throw new InvalidOperationException($"Not found between {from} and {to}.");
    }

    /// <summary>The defaults, until something changes them. It keeps nothing in a file.</summary>
    public class DefaultTheme : DispatchProxy
    {
        private readonly List<ThemeValues> _before = [];
        private ThemeValues _values = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method!.Name)
            {
                case "get_Current": return _values;
                case "get_Presets": return Array.Empty<ThemePreset>();
                case nameof(ITheme.Set): return Change((IEnumerable<KeyValuePair<string, string>>)args![0]!, (string)args[1]!);
                case nameof(ITheme.Reset):
                    var names = (IReadOnlyCollection<string>)args![0]!;
                    return Change(ThemeRole.All.Where(role => names.Count == 0 || names.Contains(role.Name))
                        .Select(role => KeyValuePair.Create(role.Name, role.Default)), (string)args[1]!);
                case nameof(ITheme.Undo) when _before.Count == 0: throw new ThemeException("There is nothing to take back.");
                case nameof(ITheme.Undo):
                    (_values, _before[^1]) = (_before[^1], _values);
                    _before.RemoveAt(_before.Count - 1);
                    return new ThemeChange("undone", [], true);
                default: return null;
            }
        }

        private ThemeChange Change(IEnumerable<KeyValuePair<string, string>> values, string by)
        {
            _before.Add(_values);
            _values = _values.With(values.Select(value => KeyValuePair.Create(ThemeRole.Find(value.Key)!, value.Value)), _values.Version + 1);
            return new ThemeChange($"{by} changed it.", [], false);
        }
    }

    /// <summary>English in capitals, so that a text that nobody can translate stands out.</summary>
    public class Translation : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == "Fetch" ? args![^1] : null;
        }
    }
}

/// <summary>A panel in the place that the workspaces have for the chat, whose module is not here.</summary>
public sealed class ChatStandIn : IEditorPanel
{
    public string Id => MapWorkspace.ChatPanelId;

    public string Title => "Chat";

    public void Draw(IPanelUi ui)
    {
        ui.Text("Nobody answers here.");
    }
}

/// <summary>Opens the drawings of a module that the map editor knows nothing about.</summary>
public sealed class DrawingOpener(IVirtualFileSystem project) : IFileOpener
{
    public bool CanOpen(string path)
    {
        return path.EndsWith(".drawing", StringComparison.Ordinal);
    }

    public void Open(string path, string by)
    {
        if (path.Contains("broken"))
        {
            throw new LevelEditException("broken", "This drawing is broken.");
        }

        project.Write("opened.txt", System.Text.Encoding.UTF8.GetBytes($"{by} opened {path}"));
    }
}
