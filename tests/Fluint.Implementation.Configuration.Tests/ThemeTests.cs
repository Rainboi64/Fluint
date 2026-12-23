//
// ThemeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using Fluint.Configuration.Base;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.UI;
using Fluint.UI.Base;
using ImGuiNET;
using Newtonsoft.Json.Linq;
using Xunit;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Configuration.Tests;

public class ThemeTests : IDisposable
{
    private readonly RecordingLogger _log;
    private readonly ILogger _logger;
    private readonly string _root = Directory.CreateTempSubdirectory("fluint-theme-").FullName;

    public ThemeTests()
    {
        _logger = DispatchProxy.Create<ILogger, RecordingLogger>();
        _log = (RecordingLogger)(object)_logger;
        Directory.CreateDirectory(Path.Combine(_root, "UI"));
    }

    private string FilePath => Path.Combine(_root, "UI", "ThemeConfiguration.json");

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private Theme Start(string json = null)
    {
        if (json != null)
        {
            File.WriteAllText(FilePath, json);
        }

        return new Theme(_root, _logger, 0);
    }

    private string InFile(string section, string role)
    {
        return (string)JObject.Parse(File.ReadAllText(FilePath))[section]![role];
    }

    private static ThemeChange Set(ITheme theme, params string[] values)
    {
        return theme.Set(values.Chunk(2).Select(pair => KeyValuePair.Create(pair[0], pair[1])), "tester");
    }

    // ---- the file ----

    [Fact]
    public void WhatTheFileSaysIsUsed()
    {
        var theme = Start("""
            { "Colors": { "Accent": "#112233" }, "Sizes": { "FrameRounding": 3, "WindowPadding": "1 2", "FramePadding": [3, 4], "ItemSpacing": {"X": 5, "Y": 6.5} } }
            """).Current;
        Assert.Equal(0x112233u, theme[ThemeColor.Accent]);
        Assert.Equal(3, theme[ThemeSize.FrameRounding].X);
        Assert.Equal(new Vector2(1, 2), theme[ThemeSize.WindowPadding]);
        Assert.Equal(new Vector2(3, 4), theme[ThemeSize.FramePadding]);
        Assert.Equal(new Vector2(5, 6.5f), theme[ThemeSize.ItemSpacing]);
        Assert.Empty(_log.Lines);

        // What was not there has its default, and is in the file now.
        Assert.Equal(0xDDE1E8u, theme[ThemeColor.Text]);
        Assert.Equal("#DDE1E8", InFile("Colors", "Text"));
        Assert.Equal("#112233", InFile("Colors", "Accent"));
    }

    [Fact]
    public void WithoutAFileOneWithAllDefaultsIsWritten()
    {
        var theme = Start().Current;
        var json = JObject.Parse(File.ReadAllText(FilePath));
        foreach (var role in ThemeRole.All)
        {
            Assert.Equal(role.Default, theme[role]);
            Assert.Equal(role.Default, (string)json[role.IsColor ? "Colors" : "Sizes"]![role.Name]);
        }
    }

    [Fact]
    public void AnOldFileKeepsWhatWasChangedInIt()
    {
        // As the last version wrote it: every value, most of them its defaults.
        var theme = Start("""
            {
              "FrameRounding": 3.0, "ScrollbarSize": 14.0, "WindowPadding": { "X": 6.0, "Y": 6.0 }, "ItemSpacing": { "X": 2.0, "Y": 3.0 },
              "Text": { "X": 0.8, "Y": 0.8, "Z": 0.8, "W": 1.0 }, "WindowBg": { "X": 0.2, "Y": 0.0, "Z": 0.4, "W": 1.0 },
              "Button": { "X": 1.0, "Y": 0.0, "Z": 0.0, "W": 1.0 }, "Error": { "X": 1.0, "Y": 0.0, "Z": 1.0, "W": 1.0 },
              "BorderShadow": { "X": 0.92, "Y": 0.91, "Z": 0.88, "W": 0.0 }, "PlotLines": { "X": 0.0, "Y": 0.0, "Z": 0.0, "W": 0.0 },
              "Map": { "Accent": "#112233", "Raised": "#445566", "Pane": "#16191E" }
            }
            """).Current;
        Assert.Equal("#112233", theme[ThemeRole.Find("accent")!]);
        Assert.Equal("#330066", theme[ThemeRole.Find("panel")!]);
        Assert.Equal("#445566", theme[ThemeRole.Find("raised")!]); // The map editor's own colour goes before the classic button.
        Assert.Equal("#FF00FF", theme[ThemeRole.Find("problem")!]);
        Assert.Equal("3", theme[ThemeRole.Find("frame_rounding")!]);
        Assert.Equal("2 3", theme[ThemeRole.Find("item_spacing")!]);

        // Not changed by a person, so the new defaults count.
        foreach (var name in new[] { "text", "scrollbar_size", "window_padding", "pane", "border", "hover" })
        {
            Assert.Equal(ThemeRole.Find(name)!.Default, theme[ThemeRole.Find(name)!]);
        }

        Assert.Equal(["Colors", "Sizes"], JObject.Parse(File.ReadAllText(FilePath)).Properties().Select(property => property.Name));
        Assert.Contains("BorderShadow", File.ReadAllText(Path.ChangeExtension(FilePath, ".old.json")));

        // The second start finds a new file and has nothing to say.
        _log.Lines.Clear();
        Assert.Equal("#330066", Start().Current[ThemeRole.Find("panel")!]);
        Assert.Empty(_log.Lines);
    }

    [Fact]
    public void AWrongValueInTheFileOnlyAffectsItself()
    {
        var theme = Start("""{ "Colors": { "Accent": "purple", "Text": "#112233", "Acent": "#112233" }, "Sizes": { "FrameRounding": 400 } }""");
        Assert.Equal(0xF2B155u, theme.Current[ThemeColor.Accent]);
        Assert.Equal(4, theme.Current[ThemeSize.FrameRounding].X);
        Assert.Equal(0x112233u, theme.Current[ThemeColor.Text]);
        Assert.Contains(_log.Lines, line => line.Contains("Accent: \"purple\""));
        Assert.Contains(_log.Lines, line => line.Contains("\"400\" is outside of 0 to 30"));
        Assert.Contains(_log.Lines, line => line.Contains("no \"Acent\""));

        // Saving something else leaves the person's text alone; setting that role replaces it.
        Set(theme, "text", "#445566");
        Assert.Equal("purple", InFile("Colors", "Accent"));
        Assert.Null(theme.Reset(["accent"], "tester"));
        Assert.Equal("#F2B155", InFile("Colors", "Accent"));
    }

    [Fact]
    public void AFileThatIsNotJsonIsNeverWrittenOver()
    {
        const string broken = """{ "Colors": { "Accent": "#112233" """;
        var theme = Start(broken);
        Assert.Equal(0xF2B155u, theme.Current[ThemeColor.Accent]);
        Assert.Contains("cannot be read", Assert.Throws<ThemeException>(() => Set(theme, "accent", "#800080")).Message);
        Assert.Equal(broken, File.ReadAllText(FilePath));

        File.WriteAllText(FilePath, broken + "}}");
        Set(theme, "text", "#800080");
        Assert.Equal(0x112233u, theme.Current[ThemeColor.Accent]);
        Assert.Equal("#112233", InFile("Colors", "Accent"));
    }

    [Fact]
    public void AnEditedFileShowsWithoutARestart()
    {
        var theme = Start();
        var version = theme.Current.Version;
        Assert.Equal(version, theme.Current.Version);

        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("#F2B155", "#80008"));
        Assert.True(SpinWait.SpinUntil(() => theme.Current.Version == version && _log.Lines.Count > 0, 5000));
        Assert.Contains("\"#80008\" is not a colour", _log.Lines[0]);
        Assert.Equal(0xF2B155u, theme.Current[ThemeColor.Accent]);

        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("#80008", "#800080"));
        Assert.True(SpinWait.SpinUntil(() => theme.Current[ThemeColor.Accent] == 0x800080, 5000));
        Assert.True(theme.Current.Version > version);
        Assert.Equal("The theme file changed Accent, #F2B155 to #800080.", theme.LastChange!.Text);
        theme.Undo("tester");
        Assert.Equal("#F2B155", InFile("Colors", "Accent"));
    }

    [Fact]
    public void AnEditAMomentAgoIsNotLostByAChange()
    {
        var theme = new Theme(_root, _logger, int.MaxValue);
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("#DDE1E8", "#112233"));
        Set(theme, "accent", "#800080");
        Assert.Equal("#112233", InFile("Colors", "Text"));
        Assert.Equal(0x112233u, theme.Current[ThemeColor.Text]);
        Assert.Equal(0x800080u, theme.Current[ThemeColor.Accent]);
    }

    // ---- changes ----

    [Fact]
    public void AChangeCountsAtOnceIsSavedAndCanBeUndone()
    {
        var theme = Start();
        var before = theme.Current;
        var change = Set(theme, "accent", "#800080", "window-padding", "10,8.5", "FrameRounding", "2");
        Assert.Equal(["Accent", "WindowPadding", "FrameRounding"], change.Roles);
        Assert.Equal("tester changed Accent, WindowPadding, FrameRounding.", change.Text);
        Assert.Same(change, theme.LastChange);
        Assert.True(theme.Current.Version > before.Version);
        Assert.Equal(0xF2B155u, before[ThemeColor.Accent]); // Whoever holds the old values keeps them.
        Assert.Equal("10 8.5", InFile("Sizes", "WindowPadding"));
        Assert.Equal(new Vector2(10, 8.5f), new Theme(_root, _logger, 0).Current[ThemeSize.WindowPadding]);

        Set(theme, "accent", "#112233");
        Assert.Null(Set(theme, "accent", "#112233"));
        theme.Reset([], "tester");
        Assert.All(ThemeRole.All, role => Assert.Equal(role.Default, theme.Current[role]));

        Assert.True(theme.Undo("tester").IsUndo);
        Assert.Equal(0x112233u, theme.Current[ThemeColor.Accent]);
        theme.Undo("tester");
        Assert.Equal(0x800080u, theme.Current[ThemeColor.Accent]);
        var version = theme.Current.Version;
        theme.Undo("tester");
        Assert.True(theme.Current.Version > version);
        Assert.All(ThemeRole.All, role => Assert.Equal(before[role], theme.Current[role]));
        Assert.Equal("#F2B155", InFile("Colors", "Accent"));
        Assert.Throws<ThemeException>(() => theme.Undo("tester"));
    }

    [Theory]
    [InlineData("accent", "purple", "#RRGGBB")]
    [InlineData("accent", "#12345", "#RRGGBB")]
    [InlineData("accent", "", "#RRGGBB")]
    [InlineData("frame_rounding", "-1", "0 to 30")]
    [InlineData("frame_rounding", "NaN", "0 to 30")]
    [InlineData("frame_rounding", "1 2", "one number")]
    [InlineData("window_padding", "12", "two numbers")]
    [InlineData("acent", "#112233", "accent_hover")]
    [InlineData("text", "#112233", "twice")]
    public void ABadValueIsRefusedWithAReasonAndChangesNothing(string role, string value, string reason)
    {
        var theme = Start();
        var (values, file) = (theme.Current, File.ReadAllText(FilePath));
        Assert.Contains(reason, Assert.Throws<ThemeException>(() => Set(theme, "text", "#800080", role, value)).Message);
        Assert.Same(values, theme.Current);
        Assert.Equal(file, File.ReadAllText(FilePath));
        Assert.Null(theme.LastChange);
    }

    [Fact]
    public void WhatCannotBeSavedIsNotChanged()
    {
        var theme = Start();
        File.Delete(FilePath);
        Directory.CreateDirectory(FilePath); // Nothing can be written under this name now.
        var values = theme.Current;
        Assert.Contains("cannot be saved", Assert.Throws<ThemeException>(() => Set(theme, "accent", "#800080")).Message);
        Assert.Equal(values[ThemeColor.Accent], theme.Current[ThemeColor.Accent]);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "UI")));
    }

    // ---- ImGui ----

    [Fact]
    public void EveryPartOfImGuiHasARole()
    {
        Assert.Equal(Enum.GetValues<ImGuiCol>().Where(part => part != ImGuiCol.COUNT).Order(), ImGuiTheme.Colors.Select(entry => entry.Part).Order());
    }

    public class RecordingLogger : DispatchProxy
    {
        public List<string> Lines { get; } = [];

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method!.Name == nameof(ILogger.Warning))
            {
                Lines.Add(string.Join(' ', args));
            }

            return null;
        }
    }
}
