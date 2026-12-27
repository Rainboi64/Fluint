//
// ShowingLab.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Graphics.API.Common.Input;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Showings;
using Fluint.Layer.UI.Panels;
using Fluint.Showings;
using ImGuiNET;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>The whole window with the module that shows things. Its hand goes to the editor and to ImGui, as the window passes it on.</summary>
internal sealed class ShowingLab : IDisposable
{
    private static readonly (Key Key, ImGuiKey Same)[] Keys =
    [
        .. Enumerable.Range(0, 26).Select(i => (Key.A + i, ImGuiKey.A + i)), .. Enumerable.Range(0, 10).Select(i => (Key.D0 + i, ImGuiKey._0 + i)),
        (Key.Enter, ImGuiKey.Enter), (Key.Escape, ImGuiKey.Escape), (Key.Tab, ImGuiKey.Tab), (Key.Space, ImGuiKey.Space), (Key.Down, ImGuiKey.DownArrow), (Key.Up, ImGuiKey.UpArrow)
    ];

    private int _frames;

    /// <param name="bindings">Keys that the person has changed.</param>
    public ShowingLab(params Binding[] bindings)
    {
        Lab = new WindowLab(commander: true, workspace: null, bindings: bindings.Length == 0 ? null : new SettingsTests.Settings(bindings), more:
        [
            typeof(InputScript), .. typeof(Player).Assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(Layer.IModule).IsAssignableFrom(type))
        ]);
        Script = Lab.Packet.GetSingleton<IInputScript>();
        Player = (Player)Lab.Packet.GetSingleton<IShowings>();
        (Player.Clock, Player.Hurry) = (() => _frames / 60.0, 6);
    }

    public WindowLab Lab { get; }

    public Player Player { get; }

    public IInputScript Script { get; }

    public MapController Map => Lab.Map;

    public LevelWorkspace Workspace => Lab.Workspace;

    /// <summary>Every sentence that was at the bottom, and all keys that were shown.</summary>
    public List<string> Said { get; } = [];

    /// <summary>The keys that stood on the plate, by the sentence of their step.</summary>
    public Dictionary<string, string> Shown { get; } = [];

    /// <summary>The keys that really went down, one after the other.</summary>
    public List<Key> Pressed { get; } = [];

    public void Dispose()
    {
        Lab.Dispose();
    }

    public void Frame(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            _frames++;
            var before = Script.Current;
            Script.NextFrame();
            Pass(before, Script.Current);
            Pressed.AddRange(Script.Current?.Keys.Except(before?.Keys ?? new HashSet<Key>()) ?? []);
            Lab.Frame();
        }
    }

    /// <summary>Lets it play to its end.</summary>
    public void Watch(int most = 6000)
    {
        for (var i = 0; Player.Now?.Phase == ShowingPhase.Playing; i++)
        {
            Assert.True(i < most, $"It still plays: {Player.Now}");
            Frame();
            if (Player is { Now: { Phase: ShowingPhase.Playing } on, Keys.Count: > 0 })
            {
                Shown[on.Showing.Steps[on.Step].Says] = string.Join(' ', Player.Keys.Select(key => key.Name));
            }

            if (Player.Now is { Phase: ShowingPhase.Playing } now && (Said.Count == 0 || Said[^1] != now.Showing.Steps[now.Step].Says))
            {
                Said.Add(now.Showing.Steps[now.Step].Says);
            }
        }

        Assert.Null(Player.Problem);
    }

    /// <summary>The person has their turn, and does step after step. Says how many times they had to begin.</summary>
    public int TakeTurn()
    {
        var times = 0;
        for (; Player.Now?.Phase == ShowingPhase.Turn; times++)
        {
            Assert.True(times < 20, $"It does not notice that this was done: {Player.Now} {Text("showings.line")}");
            Assert.NotEmpty(Player.Turn);
            Player.DoIt();
            for (var i = 0; Player.Hand != null; i++)
            {
                Assert.True(i < 6000, "It goes on and on.");
                Frame();
            }

            Frame(3);
        }

        Assert.Null(Player.Problem);
        return times;
    }

    public string? Text(string panel)
    {
        return string.Join(" | ", Lab.Panels.Read(panel).Controls.Select(control => control.Label));
    }

    public void PressIn(string panel, string control)
    {
        using (Lab.As(CommandCaller.Person(Workspace.Map.User)))
        {
            Lab.Panels.Press(panel, control);
        }
    }

    // As the window does: the editor asks for what is held, and ImGui hears events.
    private void Pass(InputScriptFrame? before, InputScriptFrame? now)
    {
        if (before == null && now == null)
        {
            return;
        }

        var io = ImGui.GetIO();
        now ??= before! with { Keys = new HashSet<Key>(), Buttons = new HashSet<MouseButton>(), Text = "", Scroll = default };
        io.AddMousePosEvent(now.Pointer.X, now.Pointer.Y);
        Lab.Input.MouseLocation = now.Pointer;
        Lab.Input.MouseScrollDelta = now.Scroll;
        if (now.Scroll != default)
        {
            io.AddMouseWheelEvent(now.Scroll.X, now.Scroll.Y);
        }

        foreach (var key in (before?.Keys ?? new HashSet<Key>()).Union(now.Keys))
        {
            var isDown = now.Keys.Contains(key);
            if (isDown)
            {
                Lab.Input.Press(key);
            }
            else
            {
                Lab.Input.Release(key);
            }

            foreach (var (_, same) in Keys.Where(known => known.Key == key))
            {
                io.AddKeyEvent(same, isDown);
            }
        }

        io.AddKeyEvent(ImGuiKey.ModShift, now.Keys.Contains(Key.LeftShift));
        io.AddKeyEvent(ImGuiKey.ModCtrl, now.Keys.Contains(Key.LeftControl));
        io.AddMouseButtonEvent(0, now.Buttons.Contains(MouseButton.Left));
        if (now.Buttons.Contains(MouseButton.Left))
        {
            Lab.Input.Press(MouseButton.Left);
        }
        else
        {
            Lab.Input.Release(MouseButton.Left);
        }

        foreach (var letter in now.Text)
        {
            io.AddInputCharacter(letter);
        }
    }
}
