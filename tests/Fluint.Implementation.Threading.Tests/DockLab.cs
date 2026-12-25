#nullable enable

using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Localization;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.SDK.Base;
using Fluint.UI.Base.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>Docked panels in real ImGui frames, with a mouse that drags them, and the real command gateway.</summary>
public sealed class DockLab : IDisposable
{
    /// <summary>The panels begin below a menu.</summary>
    public static readonly Vector2 Corner = new(0, 80);

    public static readonly Vector2 Space = new(1200, 700);

    private readonly IntPtr _context = ImGui.CreateContext();
    private readonly Type[] _more;
    private ModulePacket _packet;

    /// <param name="states">What was stored before.</param>
    /// <param name="more">Modules besides the usual ones.</param>
    public DockLab(FakeStates? states = null, params Type[] more)
    {
        _more = more;
        States = states ?? new FakeStates();
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigWindowsMoveFromTitleBarOnly = true;
        io.DisplaySize = Corner + Space + new Vector2(0, 30);
        io.DeltaTime = 1 / 60f;
        io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out _, out _);
        _packet = Start();
    }

    public FakeStates States { get; }

    public IPanelLayout Layout { get; private set; } = null!;

    public IPanelHost Host { get; private set; } = null!;

    public ICommandGateway Gateway { get; private set; } = null!;

    /// <summary>What the last frame said about the mouse.</summary>
    public string? Pointed { get; private set; }

    public PanelFrame Next { get; set; } = new(new(Corner.X, Corner.Y), new(Space.X, Space.Y));

    /// <summary>Where the content of a panel is, for those that were drawn in the last frame.</summary>
    public Dictionary<string, (Vector2 Min, Vector2 Size)> Places { get; } = [];

    /// <summary>The upper left corner of their windows.</summary>
    public Dictionary<string, Vector2> Corners { get; } = [];

    /// <summary>What was typed into the panel Extra.</summary>
    public string Words { get; set; } = "";

    /// <summary>Panels whose module is gone.</summary>
    public HashSet<string> Missing { get; } = [];

    public void Dispose()
    {
        _packet.Dispose();
        ImGui.DestroyContext(_context);
    }

    /// <summary>The same database, everything else new, like after a restart.</summary>
    public void Restart(params Type[] without)
    {
        _packet.Dispose();
        _packet = Start(without);
        Frames(6);
    }

    public void Frames(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            Places.Clear();
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(Vector2.Zero);
            ImGui.SetNextWindowSize(ImGui.GetIO().DisplaySize);
            ImGui.Begin("Map", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings
                               | ImGuiWindowFlags.NoBringToFrontOnFocus);
            Layout.Draw(Next with
            {
                Update = panel =>
                {
                    Pointed = panel;
                    return false;
                }
            });
            ImGui.End();
            ImGui.Render();
        }
    }

    public void Drag(Vector2 from, Vector2 to)
    {
        var io = ImGui.GetIO();
        io.AddMousePosEvent(from.X, from.Y);
        Frames(3);
        io.AddMouseButtonEvent(0, true);
        Frames(2);
        for (var i = 1; i <= 20; i++)
        {
            var at = Vector2.Lerp(from, to, i / 20f);
            io.AddMousePosEvent(at.X, at.Y);
            Frames();
        }

        Frames(2);
        io.AddMouseButtonEvent(0, false);
        Frames(12);
    }

    public void Click(Vector2 at)
    {
        Drag(at, at);
    }

    /// <summary>Where a panel is taken to move it: its tab when it has the first one, and its handle when it is alone in its place.</summary>
    public Vector2 TabOf(string panel)
    {
        var (min, size) = Places[panel];
        return PanelTree.TabsOf(Layout.Arrangement, panel)!.Panels.Count > 1 ? min + new Vector2(24, -18) : Corners[panel] + new Vector2(size.X / 2, 4);
    }

    public CommandResult Ask(string command, object? arguments = null)
    {
        return Gateway.Invoke(PanelLab.Agent, command, JsonSerializer.SerializeToElement(arguments ?? new { }));
    }

    private ModulePacket Start(params Type[] without)
    {
        var modules = new ModuleCollection();
        modules.AddInstance(this);
        modules.AddInstance<ITheme>(DispatchProxy.Create<ITheme, DefaultTheme>());
        modules.AddInstance(DispatchProxy.Create<ILocalizationManager, PanelLab.English>());
        modules.AddInstance(DispatchProxy.Create<ILogger, PanelLab.Silent>());
        modules.AddInstance(DispatchProxy.Create<ICommandAuditLog, PanelLab.Silent>());
        var storage = DispatchProxy.Create<IApplicationStorage, FakeStorage>();
        ((FakeStorage)(object)storage).States = States;
        modules.AddInstance(storage);
        foreach (var type in new[]
                 {
                     typeof(PanelHost), typeof(PanelLayout), typeof(CommandRegistry), typeof(CommandRunner), typeof(CommandGateway),
                     typeof(CommandAccessPolicy), typeof(WorkspacesCommand), typeof(LayoutShowCommand), typeof(WorkspaceSwitchCommand),
                     typeof(WorkspaceSaveCommand), typeof(WorkspaceDeleteCommand), typeof(LayoutResetCommand), typeof(LayoutUndoCommand), typeof(LayoutOnlyViewsCommand),
                     typeof(PanelOpenCommand), typeof(PanelShowCommand), typeof(PanelSplitCommand), typeof(PanelAloneCommand), typeof(PanelCloseCommand), typeof(PanelMoveCommand), typeof(ListPanel), typeof(DetailsPanel),
                     typeof(TopPanel), typeof(SolidPanel), typeof(ExtraPanel), typeof(DrawingWorkspace), typeof(LookingWorkspace)
                 }.Concat(_more).Except(without))
        {
            Assert.True(modules.AddModule(type));
        }

        var packet = modules.GenerateModulePacket(null);
        Layout = packet.GetSingleton<IPanelLayout>();
        Host = packet.GetSingleton<IPanelHost>();
        Gateway = packet.GetSingleton<ICommandGateway>();
        return packet;
    }

    public class DefaultTheme : DispatchProxy
    {
        private readonly ThemeValues _values = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == "get_Current" ? _values : null;
        }
    }

    public class FakeStorage : DispatchProxy
    {
        public FakeStates States { get; set; } = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == "get_State" ? States : null;
        }
    }
}

/// <summary>Like the real one: it keeps text, so what comes out is never the object that went in.</summary>
public sealed class FakeStates : IStateStore
{
    public Dictionary<(string, string), string> All { get; } = [];

    public bool IsBroken { get; set; }

    public bool TryGet<T>(string scope, string key, out T value)
    {
        value = default!;
        if (IsBroken)
        {
            throw new InvalidOperationException("The disk is gone.");
        }

        if (!All.TryGetValue((scope, key), out var text))
        {
            return false;
        }

        value = JsonSerializer.Deserialize<T>(text)!;
        return true;
    }

    public T Get<T>(string scope, string key, T fallback)
    {
        return TryGet<T>(scope, key, out var value) ? value : fallback;
    }

    public void Set<T>(string scope, string key, T value)
    {
        All[(scope, key)] = IsBroken ? throw new InvalidOperationException("The disk is gone.") : JsonSerializer.Serialize(value);
    }

    public bool Remove(string scope, string key)
    {
        return All.Remove((scope, key));
    }

    public IReadOnlyList<string> Keys(string scope)
    {
        return [.. All.Keys.Where(key => key.Item1 == scope).Select(key => key.Item2)];
    }

    public DateTimeOffset? UpdatedAt(string scope, string key)
    {
        return null;
    }
}

public abstract class LabPanel(DockLab lab, string id, string title, bool isView = false) : IEditorPanel
{
    public string Id => id;

    public string Title => title;

    public bool IsView => isView;

    public void Draw(IPanelUi ui)
    {
        lab.Corners[id] = ImGui.GetWindowPos();
        lab.Places[id] = (ImGui.GetCursorScreenPos(), ImGui.GetWindowSize());
        ui.Text(title);
        More(ui);
    }

    protected virtual void More(IPanelUi ui)
    {
    }
}

public sealed class ListPanel(DockLab lab) : LabPanel(lab, "lab.list", "List");

public sealed class DetailsPanel(DockLab lab) : LabPanel(lab, "lab.details", "Details");

public sealed class ExtraPanel(DockLab lab) : LabPanel(lab, "lab.extra", "Extra"), IEditorPanel
{
    public string Words = "";

    public bool IsTallWhileTyping => true;

    protected override void More(IPanelUi ui)
    {
        ui.Compose("words", ref Words);
        lab.Words = Words;
    }
}

public sealed class TopPanel(DockLab lab) : LabPanel(lab, "lab.top", "Top", true);

public sealed class SolidPanel(DockLab lab) : LabPanel(lab, "lab.3d", "3D", true);

public sealed class DrawingWorkspace : IPanelWorkspace
{
    public string Id => "drawing";

    public string Title => "Drawing";

    public int Order => 0;

    public PanelArrangement Arrangement => new(new PanelSplit(PanelDirection.Across, 0.2f, new PanelTabs(["lab.list"]),
        new PanelSplit(PanelDirection.Across, 0.75f,
            new PanelSplit(PanelDirection.Down, 0.5f, new PanelTabs(["lab.top"]), new PanelTabs(["lab.3d"])),
            new PanelTabs(["lab.details"]))));
}

public sealed class LookingWorkspace : IPanelWorkspace
{
    public string Id => "looking";

    public string Title => "Looking";

    public int Order => 1;

    public PanelArrangement Arrangement => new(new PanelSplit(PanelDirection.Across, 0.7f, new PanelTabs(["lab.3d"]),
        new PanelTabs(["lab.list", "lab.details"], "lab.details")));
}
