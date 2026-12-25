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

        // What was not there has its default, and stays out of the file, so that it follows when the default changes.
        Assert.Equal(0xECECEEu, theme[ThemeColor.Text]);
        Assert.Null(InFile("Colors", "Text"));
        Assert.Equal("#112233", InFile("Colors", "Accent"));
    }

    [Fact]
    public void WithoutAFileOneWithoutValuesIsWritten()
    {
        var theme = Start().Current;
        Assert.All(ThemeRole.All, role => Assert.Equal(role.Default, theme[role]));
        Assert.True(JToken.DeepEquals(JObject.Parse("""{ "Version": 2, "Colors": {}, "Sizes": {} }"""), JObject.Parse(File.ReadAllText(FilePath))));
    }

    [Fact]
    public void TheDefaultsAreGreyWithLavenderAndHardlyRound()
    {
        var theme = new ThemeValues();
        Assert.Equal((0xB79CF0u, 0x7D62C4u), (theme[ThemeColor.Accent], theme[ThemeColor.AccentFill]));
        Assert.All(ThemeRole.All.Where(role => role.Name.EndsWith("Rounding")), role => Assert.Equal("5", role.Default));
        foreach (var color in Enum.GetValues<ThemeColor>().Where(color => color <= ThemeColor.Faint))
        {
            var parts = new[] { theme[color] >> 16, (theme[color] >> 8) & 255, theme[color] & 255 };
            Assert.True(parts.Max() - parts.Min() <= 8, $"{color} is not grey.");
        }
    }

    [Theory]
    [InlineData(ThemeColor.Text)]
    [InlineData(ThemeColor.Muted)]
    [InlineData(ThemeColor.Accent)]
    [InlineData(ThemeColor.AccentHover)]
    [InlineData(ThemeColor.Problem)]
    public void EveryLookCanBeRead(ThemeColor text)
    {
        // 4.5 is what the web asks for. The question whether code may run is drawn with these too.
        foreach (var preset in Start().Presets)
        {
            foreach (var behind in new[] { ThemeColor.Backdrop, ThemeColor.Field, ThemeColor.Pane, ThemeColor.Panel, ThemeColor.Raised })
            {
                var contrast = ThemeValues.Contrast(preset.Values[text], preset.Values[behind]);
                Assert.True(contrast >= 4.5, $"{preset.Id}: {text} on {behind}: {contrast:0.0}");
            }
        }
    }

    [Fact]
    public void WhatIsWrittenOnAFilledButtonCanBeReadWhateverItsColourIs()
    {
        foreach (var fill in new[] { ThemeColor.AccentFill, ThemeColor.AccentPressed })
        {
            Assert.All(Start().Presets, preset => Assert.True(ThemeValues.Contrast(preset.Values[preset.Values.TextOn(fill)], preset.Values[fill]) >= 4.5, $"{preset.Id}: {fill}"));
        }

        var theme = Start();
        Assert.Equal(ThemeColor.Hovered, theme.Current.TextOn(ThemeColor.AccentFill));
        Set(theme, "accent_fill", "#FFFFAA");
        Assert.Equal(ThemeColor.Backdrop, theme.Current.TextOn(ThemeColor.AccentFill));
    }

    // ---- looks to choose from ----

    [Fact]
    public void TheFormerLookCanBeChosenAndTakenBack()
    {
        var theme = Start();
        Set(theme, "text", "#112233");
        Assert.Equal("tester chose the look Purple.", theme.Use("Purple", "tester")!.Text);
        Assert.Equal((0xED6AFFu, 0xCCCCCCu, 0x242424u), (theme.Current[ThemeColor.Accent], theme.Current[ThemeColor.Text], theme.Current[ThemeColor.Panel]));
        Assert.Equal((0f, 0x1A1A1Au), (theme.Current[ThemeSize.FrameRounding].X, theme.Current[ThemeColor.Field]));
        Assert.Null(theme.Use("purple", "tester"));
        Assert.Equal("purple", Assert.Single(theme.Presets, preset => preset.Is(theme.Current)).Id);

        // It is saved like everything else that was chosen, and is one step to take back.
        Assert.Equal(0xED6AFFu, Start().Current[ThemeColor.Accent]);
        theme.Undo("tester");
        Assert.Equal((0x112233u, 0xB79CF0u), (theme.Current[ThemeColor.Text], theme.Current[ThemeColor.Accent]));

        theme.Use("lavender", "tester");
        Assert.All(ThemeRole.All, role => Assert.Equal(role.Default, theme.Current[role]));
        Assert.Contains("lavender, purple", Assert.Throws<ThemeException>(() => theme.Use("pink", "tester")).Message);
    }

    [Fact]
    public void WhatAPersonSavedBeforeTheNewLookStaysTheirs()
    {
        // As the version before wrote it: only what somebody chose.
        var theme = Start("""{ "Version": 2, "Colors": { "Accent": "#ED6AFF", "Panel": "#101010" }, "Sizes": { "FrameRounding": 3 } }""").Current;
        Assert.Equal((0xED6AFFu, 0x101010u, 3f), (theme[ThemeColor.Accent], theme[ThemeColor.Panel], theme[ThemeSize.FrameRounding].X));
        Assert.Equal(0xECECEEu, theme[ThemeColor.Text]);
    }

    // As the version before this one wrote it: every value, also those that nobody changed.
    private const string Complete = """
        {
          "Colors": {
            "Backdrop": "#101216", "Pane": "#16191E", "Panel": "#1C1F25", "Raised": "#262A32", "Hover": "#313742", "Pressed": "#3B4250",
            "Border": "#2A2F38", "Text": "#DDE1E8", "Muted": "#8D95A3", "Faint": "#5E6673", "Accent": "#F2B155", "AccentHover": "#FFC673",
            "AccentPressed": "#D99A42", "Pending": "#6FD6B4", "Problem": "#F07A72", "Other": "#AE8CFF", "AxisX": "#E5626B", "AxisY": "#7DC25F",
            "AxisZ": "#5A9CF0", "Wire": "#8C98AB", "Entity": "#5CC4D6", "Hovered": "#F7F9FC", "Surface": "#999EA8", "GridMinor": "#1D2127",
            "GridMajor": "#272C34", "GridCoarse": "#343B46", "GroundMinor": "#3A414C", "GroundMajor": "#59626F", "Success": "#8AC726",
            "Warning": "#FFB333", "Information": "#66B8F2", "Debug": "#FFCC38"
          },
          "Sizes": {
            "WindowPadding": "12 12", "WindowRounding": 6, "ChildRounding": 0, "PopupRounding": 6, "FramePadding": "8 4", "FrameRounding": 4,
            "ItemSpacing": "8 6", "ItemInnerSpacing": "6 4", "IndentSpacing": 16, "ScrollbarSize": 10, "ScrollbarRounding": 6, "GrabMinSize": 12,
            "GrabRounding": 0, "TabRounding": 0, "WindowBorderSize": 0, "PopupBorderSize": 1
          }
        }
        """;

    [Fact]
    public void ValuesNobodyChangedFollowTheNewDefaults()
    {
        var theme = Start(Complete).Current;
        Assert.All(ThemeRole.All, role => Assert.Equal(role.Default, theme[role]));
        Assert.True(JToken.DeepEquals(JObject.Parse("""{ "Version": 2, "Colors": {}, "Sizes": {} }"""), JObject.Parse(File.ReadAllText(FilePath))));
        Assert.Empty(_log.Lines);
    }

    [Fact]
    public void ValuesAPersonChangedStay()
    {
        var theme = Start(Complete.Replace("\"Text\": \"#DDE1E8\"", "\"Text\": \"#112233\"").Replace("\"AxisX\": \"#E5626B\"", "\"AxisX\": \"#FF0000\"")
            .Replace("\"FrameRounding\": 4", "\"FrameRounding\": 6").Replace("\"Other\": \"#AE8CFF\"", "\"Other\": \"#ED6AFF\"")
            .Replace("\"8 6\"", "[3, 4]").Replace("\"8 4\"", "\"8,4\"")).Current;
        Assert.Equal("#112233", theme[ThemeRole.Find("text")!]);
        Assert.Equal("6", theme[ThemeRole.Find("frame_rounding")!]);
        Assert.Equal("3 4", theme[ThemeRole.Find("item_spacing")!]);
        Assert.Equal(0xB79CF0u, theme[ThemeColor.Accent]);
        Assert.True(JToken.DeepEquals(JObject.Parse("""
            { "Version": 2, "Colors": { "Text": "#112233", "Other": "#ED6AFF", "AxisX": "#FF0000" }, "Sizes": { "FrameRounding": 6, "ItemSpacing": [3, 4] } }
            """), JObject.Parse(File.ReadAllText(FilePath))), File.ReadAllText(FilePath));
    }

    [Fact]
    public void AFormerDefaultIsOnlyReplacedOnce()
    {
        // Whoever wants orange back gets it, and keeps it.
        Set(Start(Complete), "accent", "#F2B155", "frame_rounding", "4");
        var file = File.ReadAllText(FilePath);
        for (var i = 0; i < 2; i++)
        {
            var theme = Start().Current;
            Assert.Equal(0xF2B155u, theme[ThemeColor.Accent]);
            Assert.Equal(4, theme[ThemeSize.FrameRounding].X);
            Assert.Equal(file, File.ReadAllText(FilePath));
        }
    }

    [Fact]
    public void AnOlderFileThatArrivesWhileTheProgramRunsCountsTheSame()
    {
        var theme = Start();
        File.WriteAllText(FilePath, Complete.Replace("#DDE1E8", "#112233"));
        Set(theme, "muted", "#445566");
        Assert.Equal((0x112233u, 0xB79CF0u), (theme.Current[ThemeColor.Text], theme.Current[ThemeColor.Accent]));
        Assert.Equal(["Text", "Muted"], ((JObject)JObject.Parse(File.ReadAllText(FilePath))["Colors"])!.Properties().Select(entry => entry.Name));
    }

    [Theory]
    [InlineData("""{ "Warning": { "X": 0.54, "Y": 0.78, "Z": 0.15, "W": 1.0 }, "Information": { "X": 0.09, "Y": 0.5, "Z": 0.76, "W": 1.0 } }""")]
    [InlineData("""{ "Warning": { "X": 1.0, "Y": 0.7, "Z": 0.2, "W": 1.0 }, "Information": { "X": 0.4, "Y": 0.72, "Z": 0.95, "W": 1.0 } }""")]
    // What the version before this one made of the first.
    [InlineData("""{ "Colors": { "Warning": "#8AC726", "Information": "#1780C2" }, "Sizes": {} }""")]
    public void TheFirstColoursOfMessagesAreNobodysChoice(string json)
    {
        var theme = Start(json).Current;
        Assert.Equal((0xFFB333u, 0x66B8F2u), (theme[ThemeColor.Warning], theme[ThemeColor.Information]));
        Assert.Null(InFile("Colors", "Warning"));
        Assert.Null(InFile("Colors", "Information"));
    }

    [Fact]
    public void AnOldSizeThatIsTheFormerDefaultWasStillChosen()
    {
        // The default was 0 then, so somebody wrote this 4.
        var theme = Start("""{ "FrameRounding": 4.0, "WindowRounding": 0.0, "Map": { "Accent": "#F2B155" } }""").Current;
        Assert.Equal(4, theme[ThemeSize.FrameRounding].X);
        Assert.Equal(0xB79CF0u, theme[ThemeColor.Accent]);
        Assert.Equal(4, Start().Current[ThemeSize.FrameRounding].X);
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

        Assert.Equal(["Version", "Colors", "Sizes"], JObject.Parse(File.ReadAllText(FilePath)).Properties().Select(property => property.Name));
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
        Assert.Equal(0xB79CF0u, theme.Current[ThemeColor.Accent]);
        Assert.Equal(5, theme.Current[ThemeSize.FrameRounding].X);
        Assert.Equal(0x112233u, theme.Current[ThemeColor.Text]);
        Assert.Contains(_log.Lines, line => line.Contains("Accent: \"purple\""));
        Assert.Contains(_log.Lines, line => line.Contains("\"400\" is outside of 0 to 30"));
        Assert.Contains(_log.Lines, line => line.Contains("no \"Acent\""));

        // Saving something else leaves the person's text alone; a reset of that role takes it out.
        Set(theme, "text", "#445566");
        Assert.Equal("purple", InFile("Colors", "Accent"));
        Assert.Null(theme.Reset(["accent"], "tester"));
        Assert.Null(InFile("Colors", "Accent"));
    }

    [Fact]
    public void AFileThatIsNotJsonIsNeverWrittenOver()
    {
        const string broken = """{ "Colors": { "Accent": "#112233" """;
        var theme = Start(broken);
        Assert.Equal(0xB79CF0u, theme.Current[ThemeColor.Accent]);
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
        var theme = Start("""{ "Version": 2, "Colors": { "Accent": "#445566" } }""");
        var version = theme.Current.Version;
        Assert.Equal(version, theme.Current.Version);

        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("#445566", "#80008"));
        Assert.True(SpinWait.SpinUntil(() => theme.Current.Version == version && _log.Lines.Count > 0, 5000));
        Assert.Contains("\"#80008\" is not a colour", _log.Lines[0]);
        Assert.Equal(0x445566u, theme.Current[ThemeColor.Accent]);

        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("#80008", "#800080"));
        Assert.True(SpinWait.SpinUntil(() => theme.Current[ThemeColor.Accent] == 0x800080, 5000));
        Assert.True(theme.Current.Version > version);
        Assert.Equal("The theme file changed Accent, #445566 to #800080.", theme.LastChange!.Text);
        theme.Undo("tester");
        Assert.Equal("#445566", InFile("Colors", "Accent"));
    }

    [Fact]
    public void AnEditAMomentAgoIsNotLostByAChange()
    {
        var theme = new Theme(_root, _logger, int.MaxValue);
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"Colors\": {}", "\"Colors\": { \"Text\": \"#112233\" }"));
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
        Assert.Equal(0xB79CF0u, before[ThemeColor.Accent]); // Whoever holds the old values keeps them.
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
        Assert.Null(InFile("Colors", "Accent"));
        Assert.Throws<ThemeException>(() => theme.Undo("tester"));
    }

    [Fact]
    public void ADragIsOneUndoStepAndIsSavedWhenItIsOver()
    {
        var theme = Start();
        Set(theme, "text", "#112233");
        _log.Told.Clear();
        Drag("#100000", false);
        for (var i = 2; i <= 9; i++)
        {
            Assert.NotNull(Drag($"#{i}00000", true));
        }

        Assert.Null(Drag("#900000", true));
        Assert.Equal("tester changed Accent, #B79CF0 to #900000.", theme.LastChange!.Text);
        Assert.Equal(0x900000u, theme.Current[ThemeColor.Accent]);
        Assert.Equal("#100000", InFile("Colors", "Accent"));
        Assert.True(SpinWait.SpinUntil(() => theme.Current != null && InFile("Colors", "Accent") == "#900000", 5000));
        Assert.Equal(0x900000u, theme.Current[ThemeColor.Accent]);
        Assert.Equal(2, _log.Told.Count); // Where it began and where it ended.

        theme.Undo("tester");
        Assert.Equal(0xB79CF0u, theme.Current[ThemeColor.Accent]);
        Assert.Equal(0x112233u, theme.Current[ThemeColor.Text]);

        // What does not go on with the newest change is one of its own.
        Drag("#200000", true);
        Set(theme, "text", "#445566");
        Drag("#300000", true);
        theme.Undo("tester");
        Assert.Equal(0x200000u, theme.Current[ThemeColor.Accent]);
        return;

        ThemeChange Drag(string color, bool amend)
        {
            return theme.Set([KeyValuePair.Create("accent", color)], "tester", amend);
        }
    }

    [Fact]
    public void ADragIsNotLostByWhatComesRightAfterIt()
    {
        var theme = Start();
        Drag("#100000", "#200000");
        // Somebody writes into the file while the drag is not saved yet.
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"Sizes\": {}", "\"Sizes\": { \"FrameRounding\": 7 }"));
        Set(theme, "text", "#112233");
        Assert.Equal((0x200000u, 7f), (theme.Current[ThemeColor.Accent], theme.Current[ThemeSize.FrameRounding].X));
        Assert.Equal("#200000", InFile("Colors", "Accent"));

        Drag("#300000", "#400000");
        theme.Dispose(); // The program ends.
        Assert.Equal("#400000", InFile("Colors", "Accent"));
        return;

        void Drag(string first, string second)
        {
            theme.Set([KeyValuePair.Create("accent", first)], "tester");
            theme.Set([KeyValuePair.Create("accent", second)], "tester", true);
        }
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

        public List<string> Told { get; } = [];

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method!.Name == nameof(ILogger.Information))
            {
                Told.Add(string.Join(' ', args));
            }

            if (method!.Name == nameof(ILogger.Warning))
            {
                Lines.Add(string.Join(' ', args));
            }

            return null;
        }
    }
}
