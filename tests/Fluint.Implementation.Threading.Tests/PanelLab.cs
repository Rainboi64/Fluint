#nullable enable

using System.Numerics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.SDK.Base;
using Fluint.UI.Base.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>Panels in real ImGui frames, without a window or a graphics card, and the real command gateway.</summary>
public sealed class PanelLab : IDisposable
{
    /// <summary>The first control of a panel starts here.</summary>
    public static readonly Vector2 Origin = new(8, 8);

    public static readonly CommandCaller Agent = CommandCaller.Agent("test-agent", "1");

    private readonly IntPtr _context = ImGui.CreateContext();
    private readonly ModulePacket _packet;

    /// <param name="first">What the panel <c>test.first</c> draws.</param>
    /// <param name="second">What the panel <c>test.second</c> draws. Its id can be changed with <see cref="PanelScript.SecondId" />.</param>
    /// <param name="secondId">The id of the second panel.</param>
    public PanelLab(Action<IPanelUi>? first = null, Action<IPanelUi>? second = null, string secondId = "test.second")
    {
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(400, 700);
        io.DeltaTime = 1 / 60f;
        io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out _, out _);

        Script = new PanelScript { First = first ?? (_ => { }), Second = second ?? (_ => { }), SecondId = secondId };
        var modules = new ModuleCollection();
        modules.AddInstance(Script);
        modules.AddInstance<ITheme>(new FixedTheme());
        modules.AddInstance(DispatchProxy.Create<ILocalizationManager, English>());
        modules.AddInstance(DispatchProxy.Create<ILogger, Silent>());
        modules.AddInstance<ICommandAuditLog>(new NoAudit());
        foreach (var type in new[]
                 {
                     typeof(PanelHost), typeof(CommandRegistry), typeof(CommandRunner), typeof(CommandGateway), typeof(CommandAccessPolicy),
                     typeof(PanelsCommand), typeof(PanelReadCommand), typeof(PanelSetCommand), typeof(PanelPressCommand), typeof(PanelDropCommand), typeof(PanelWheelCommand), typeof(PanelKeysCommand), typeof(Wheel), typeof(BoomCommand),
                     typeof(LightsPanel), typeof(FirstPanel), typeof(SecondPanel)
                 })
        {
            Assert.True(modules.AddModule(type));
        }

        _packet = modules.GenerateModulePacket(null);
        Host = _packet.GetSingleton<IPanelHost>();
        Gateway = _packet.GetSingleton<ICommandGateway>();
        Runner = _packet.CreateTransient<ICommandRunner>();
    }

    public PanelScript Script { get; }

    public IPanelHost Host { get; }

    public ICommandGateway Gateway { get; }

    public ICommandRunner Runner { get; }

    public void Dispose()
    {
        _packet.Dispose();
        ImGui.DestroyContext(_context);
    }

    /// <summary>One frame with these panels, one below the other.</summary>
    public int Frame(params string[] panels)
    {
        return Frame(default(GestureSnapshot), panels);
    }

    /// <summary>The same, while something happens on the touchpad.</summary>
    public int Frame(GestureSnapshot fingers, params string[] panels)
    {
        ImGui.NewFrame();
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(300, 600));
        ImGui.Begin("panels", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove);
        foreach (var panel in panels)
        {
            Host.Draw(panel, fingers);
        }

        ImGui.End();
        ImGui.Render();
        return ImGui.GetDrawData().TotalVtxCount;
    }

    /// <summary>A click of a person. ImGui sees one thing per frame, like in the program.</summary>
    public void Click(Vector2 at, string panel = "test.first")
    {
        var io = ImGui.GetIO();
        Frame(panel);
        io.AddMousePosEvent(at.X, at.Y);
        Frame(panel);
        Frame(panel);
        io.AddMouseButtonEvent(0, true);
        Frame(panel);
        io.AddMouseButtonEvent(0, false);
        Frame(panel);
        Frame(panel);
    }

    /// <summary>Clicks into a field, replaces what is there and presses Enter.</summary>
    public void Type(Vector2 at, string text, string panel = "test.first")
    {
        var io = ImGui.GetIO();
        Click(at, panel);
        Key(ImGuiKey.End);
        for (var i = 0; i < 20; i++)
        {
            Key(ImGuiKey.Backspace);
        }

        io.AddInputCharactersUTF8(text);
        Frame(panel);
        Frame(panel);
        Key(ImGuiKey.Enter);
        return;

        void Key(ImGuiKey key)
        {
            io.AddKeyEvent(key, true);
            Frame(panel);
            io.AddKeyEvent(key, false);
            Frame(panel);
        }
    }

    /// <summary>What an agent gets when it calls a command.</summary>
    public CommandResult Ask(string command, object? arguments = null)
    {
        return Gateway.Invoke(Agent, command, JsonSerializer.SerializeToElement(arguments ?? new { }));
    }

    public static string Json(CommandResult result)
    {
        return JsonSerializer.Serialize(result.Data, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    public class English : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == "Fetch" ? args![0] is "test.first.wall_color" ? "Wandfarbe" : args[^1] : null;
        }
    }

    public class Silent : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return null;
        }
    }

    private sealed class NoAudit : ICommandAuditLog
    {
        public void Record(CommandAuditEntry entry)
        {
        }
    }

    private sealed class FixedTheme : ITheme
    {
        public ThemeValues Current { get; } = new();

        public ThemeChange? LastChange => null;

        public ThemeChange? Set(IEnumerable<KeyValuePair<string, string>> values, string by, bool amend = false)
        {
            throw new NotSupportedException();
        }

        public ThemeChange? Reset(IReadOnlyCollection<string> roles, string by)
        {
            throw new NotSupportedException();
        }

        public IReadOnlyList<ThemePreset> Presets => [];

        public ThemeChange? Use(string preset, string by)
        {
            throw new NotSupportedException();
        }

        public ThemeChange Undo(string by)
        {
            throw new NotSupportedException();
        }
    }
}

/// <summary>Lets a test say in a lambda what a panel draws.</summary>
public sealed class PanelScript : IModule
{
    public required Action<IPanelUi> First { get; set; }

    public required Action<IPanelUi> Second { get; set; }

    public required string SecondId { get; init; }
}

public sealed class FirstPanel(PanelScript script) : IEditorPanel
{
    public string Id => "test.first";

    public string Title => "First";

    public void Draw(IPanelUi ui)
    {
        script.First(ui);
    }
}

public sealed class SecondPanel(PanelScript script) : IEditorPanel
{
    public string Id => script.SecondId;

    public string Title => "Second";

    public void Draw(IPanelUi ui)
    {
        script.Second(ui);
    }
}

/// <summary>Not for agents.</summary>
[Command("boom", "Something that cannot be taken back.", Access = CommandAccess.Dangerous)]
public sealed class BoomCommand : Command<NoArguments>
{
    public int Runs { get; private set; }

    public override CommandResult Run(NoArguments arguments)
    {
        Runs++;
        return CommandResult.Text("boom");
    }
}
