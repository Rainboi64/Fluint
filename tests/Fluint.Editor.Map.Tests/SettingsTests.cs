//
// SettingsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Input.Base;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.UI;
using Newtonsoft.Json;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Keys and colours that a person changed in the settings files.</summary>
public class SettingsTests
{
    [Fact]
    public void ChangedKeysAreReadBackAndUsed()
    {
        // The file as the program writes it, with other keys for one action and none for another.
        var file = new InputBindingsConfiguration(new() { ["default"] = [
            new Binding { Tag = MapKeys.Undo, MainCombination = [Key.LeftControl, Key.U] },
            new Binding { Tag = MapKeys.Hide, MainCombination = [] }] });
        var read = JsonConvert.DeserializeObject<InputBindingsConfiguration>(JsonConvert.SerializeObject(file));
        Assert.Equal(2, read.Bindings["default"].Count);

        var settings = new Settings(read.Bindings["default"]);
        var keys = new MapKeys(settings);
        keys.DefineTools([new BlockTool()]);
        Assert.EndsWith("+U", keys.NameOf(MapKeys.Undo));
        Assert.Equal("Hide", keys.Describe("Hide", MapKeys.Hide));

        var input = new ScriptedInput();
        input.Press(Key.LeftControl, Key.U);
        Assert.True(keys.IsPressed(input, MapKeys.Undo));
        input = new ScriptedInput();
        input.Press(Key.LeftControl, Key.Z);
        Assert.False(keys.IsPressed(input, MapKeys.Undo));
        input = new ScriptedInput();
        input.Press(Key.H);
        Assert.False(keys.IsPressed(input, MapKeys.Hide));

        // What was missing is written, so that it can be found; what was there is left as it was.
        Assert.True(settings.Saved > 0);
        Assert.Single(settings.All, binding => binding.Tag == MapKeys.Undo);
        Assert.Contains(settings.All, binding => binding.Tag == "map.tool.block" && binding.MainCombination.SequenceEqual([Key.B]));

        // The second start finds everything and leaves the file alone.
        var again = new Settings(settings.All);
        new MapKeys(again).DefineTools([new BlockTool()]);
        Assert.Equal(0, again.Saved);
    }

    [Fact]
    public void AFileWithTheOldDefaultsGetsTheNewOnesOnce_AndChosenKeysStay()
    {
        var settings = new Settings([
            new Binding { Tag = MapKeys.Snap, MainCombination = [Key.G], SecondaryCombination = [] },
            new Binding { Tag = MapKeys.Delete, MainCombination = [Key.Delete], SecondaryCombination = [Key.Backspace] },
            new Binding { Tag = MapKeys.Duplicate, MainCombination = [Key.LeftControl, Key.D] },
            new Binding { Tag = MapKeys.ShowAll, MainCombination = [Key.LeftShift, Key.J], SecondaryCombination = [] }, // Chosen by a person.
            new Binding { Tag = "map.gizmo.scale", MainCombination = [Key.R], SecondaryCombination = [] }]);
        var keys = new MapKeys(settings);
        Assert.Equal("Shift+Tab", keys.NameOf(MapKeys.Snap));
        Assert.Equal([Key.X], settings.GetBinding(MapKeys.Delete).SecondaryCombination);
        Assert.Equal([Key.LeftShift, Key.D], settings.GetBinding(MapKeys.Duplicate).SecondaryCombination);
        Assert.Equal("Shift+J", keys.NameOf(MapKeys.ShowAll));
        Assert.Equal("G", keys.NameOf(MapKeys.Move));
        Assert.True(settings.Saved > 0);

        // Whoever wants an old key back after that keeps it.
        settings.GetBinding(MapKeys.Snap).MainCombination = [Key.G];
        var again = new Settings(settings.All);
        Assert.Equal("G", new MapKeys(again).NameOf(MapKeys.Snap));
        Assert.Equal(0, again.Saved);
    }

    [Fact]
    public void ColoursComeFromTheTheme()
    {
        var theme = JsonConvert.DeserializeObject<ThemeConfiguration>("""{"Map": {"Accent": "#112233", "Pane": "nonsense"}}""")!;
        var palette = new Palette(theme.Map);
        var plain = new Palette();
        Assert.Equal(new Palette(new MapColors { Text = "#112233" }).Text, palette.Accent);
        Assert.NotEqual(plain.Accent, palette.Accent);
        Assert.Equal(plain.Pane, palette.Pane);
        Assert.Equal(plain.Text, palette.Text);

        // A theme file from before the map editor says nothing about it.
        Assert.Equal(plain.Accent, new Palette(JsonConvert.DeserializeObject<ThemeConfiguration>("{}")!.Map).Accent);
    }

    [Fact]
    public void AgentsHaveShortNamesThatDiffer()
    {
        using var map = new MapDriver();
        var agents = new[] { "claude (4f2a)", "claude (9c1b)", "codex (77aa)" }.Select(name => map.Document.OpenSession(name, LevelUserKind.Agent)).ToList();
        var names = MapWindow.NamesOf(map.Document.Sessions);
        Assert.Equal(["claude", "claude 2", "codex"], agents.Select(agent => names[agent]));
    }

    private sealed class Settings(IEnumerable<Binding> bindings) : IBindingsManager
    {
        public List<Binding> All { get; } = [.. bindings];

        public int Saved { get; private set; }

        public IInputManager InputManager { get; set; } = null!;

        public Binding GetBinding(string bindName) => All.FirstOrDefault(binding => binding.Tag == bindName)!;

        public IEnumerable<Binding> GetBindings() => All;

        public void LoadBinding(Binding binding) => All.Add(binding);

        public void LoadBindings(IEnumerable<Binding> added) => All.AddRange(added);

        public void SaveCurrentCollection(string tag) => Saved++;

        public bool IsHeld(string bindName) => throw new NotSupportedException();

        public bool IsHeld(Binding binding) => throw new NotSupportedException();

        public bool IsJustPressed(string bindName) => throw new NotSupportedException();

        public bool IsJustPressed(Binding binding) => throw new NotSupportedException();

        public void LoadCollection(string collectionTag) => throw new NotSupportedException();

        public IEnumerable<Binding> GetCollection(string tag) => throw new NotSupportedException();
    }
}
