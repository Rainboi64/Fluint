//
// MaterialTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Values;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Materials as files that all levels share.</summary>
public sealed class MaterialTests : IDisposable
{
    private static readonly CommandCaller Ann = CommandCaller.Agent("ann", "1");

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-materials-").FullName;
    private readonly ICommandGateway _gateway;
    private readonly TestHost _host;

    public MaterialTests()
    {
        _host = new TestHost("base-materials", new LevelWorkspace(_folder));
        _gateway = _host.Packet.GetSingleton<ICommandGateway>();
    }

    private IMaterials Materials => _host.Packet.GetSingleton<IMaterials>();

    private IMaterialPalette Palette => _host.Packet.GetSingleton<IMaterialPalette>();

    private LevelDocument Current => _host.Workspace.Current!;

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    private JsonElement Do(string name, object? arguments = null)
    {
        var result = _gateway.Invoke(Ann, name, JsonSerializer.SerializeToElement(arguments ?? new { }));
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return Assert.IsType<JsonElement>(result.Data);
    }

    private string Fail(string name, object? arguments = null)
    {
        var result = _gateway.Invoke(Ann, name, JsonSerializer.SerializeToElement(arguments ?? new { }));
        Assert.Equal(CommandStatus.Failure, result.Status);
        return result.Message;
    }

    private void Set(string name, params string[] values)
    {
        Do("material-set", new { name, values });
    }

    private string Full(string path)
    {
        return Path.Combine(_folder, path);
    }

    private string Text(string name)
    {
        return File.ReadAllText(Full(MaterialFiles.PathFor(name)));
    }

    /// <summary>Writes a file as another program would, and waits until Fluint has seen it.</summary>
    private void Outside(string name, string? text)
    {
        OutsideBytes(name, text == null ? null : Encoding.UTF8.GetBytes(text));
    }

    private void OutsideBytes(string name, byte[]? content)
    {
        var version = Materials.Version;
        var path = Full(MaterialFiles.PathFor(name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (content == null)
        {
            File.Delete(path);
        }
        else
        {
            File.WriteAllBytes(path, content);
        }

        WaitFor(() => Materials.Version != version);
    }

    private static void WaitFor(Func<bool> condition)
    {
        var time = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(time.Elapsed.TotalSeconds < 20, "The change was not noticed.");
            Thread.Sleep(20);
        }
    }

    private static string File1(string rest)
    {
        return "{\n  \"fluint_material\": 1" + (rest == "" ? "" : ",\n  " + rest) + "\n}\n";
    }

    private void Box(string name, string material)
    {
        Do("level-edit", new { operations = new { op = "create_box", name, min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 }, material } });
    }

    private string ColorOf(string material)
    {
        return Palette.ColorOf(Current, material).ToString();
    }

    // ---- the file ----

    [Fact]
    public void AMaterialThatSaysNothingIsRoughPlaster()
    {
        var surface = DescribedValues.Of(typeof(MaterialSurface)).CreateDefault();
        Assert.Equal(new MaterialSurface(null), surface);
        Assert.Equal((1f, 0f, 0f, 0f), (new MaterialSurface(null).Roughness, new MaterialSurface(null).Metalness, new MaterialSurface(null).Glow, new MaterialSurface(null).Transparency));
    }

    [Fact]
    public void AFileHasAVersionOneValueInEachLineAndAFixedOrder()
    {
        Do("material-make", new { name = "wood", values = new[] { "fire", "surface.color=#A9774A" } });
        Assert.Equal("""
                     {
                       "fluint_material": 1,
                       "surface": {
                         "color": "#a9774a",
                         "width": 1,
                         "height": 1,
                         "roughness": 1,
                         "metalness": 0,
                         "glow": 0,
                         "transparency": 0
                       },
                       "fire": {
                         "burns": 0,
                         "seconds": 3
                       }
                     }

                     """.ReplaceLineEndings("\n"), Text("wood"));

        Set("wood", "fire.burns=0,7", "fire.seconds=5 s", "surface.width=2.5");
        Assert.Contains("\"width\": 2.5,\n", Text("wood"));
        Assert.Contains("\"burns\": 0.7,\n    \"seconds\": 5\n", Text("wood"));
    }

    [Fact]
    public void AChangeTouchesOnlyWhatItIsAbout()
    {
        const string mine = """
                            {
                              "fluint_material": 1,
                              "surface": { "color": "#ABCDEF", "width": 1.500 },
                              "fire": {
                                "burns": 0.70,
                                "from_a_newer_version": [1,  2]
                              },
                              "nobody_knows_this": {"a":1,
                                   "b" : [ 1.0, null ]}
                            }

                            """;
        Outside("wood", mine);
        Assert.False(Do("material-set", new { name = "wood", values = new[] { "surface.color=#abcdef", "fire.burns=0.7" } }).GetProperty("changed").GetBoolean() && Text("wood") == mine);
        Outside("wood", mine);
        Set("wood", "fire.seconds=9");
        Assert.Equal(mine.ReplaceLineEndings("\n").Replace("\"burns\": 0.70,\n", "\"burns\": 0.70,\n    \"seconds\": 9,\n"), Text("wood"));
        Assert.Contains("from_a_newer_version", Assert.Single(Materials.Find("wood")!.Problems));
        Assert.True(Materials.Find("wood")!.TryGet(out MaterialSurface surface));
        Assert.Equal((new MaterialColor(0xab, 0xcd, 0xef), 1.5f, 1f), (surface.Color, surface.Width, surface.Height));
    }

    [Fact]
    public void NothingIsWrittenWhenNothingIsDifferent()
    {
        Do("material-make", new { name = "wood", values = new[] { "fire.burns=0.5" } });
        var (text, version, change) = (Text("wood"), Materials.Version, Materials.LastChange);
        Assert.False(Do("material-set", new { name = "wood", values = new[] { "fire.burns=0.50", "fire" } }).GetProperty("changed").GetBoolean());
        Assert.Equal((text, version, change), (Text("wood"), Materials.Version, Materials.LastChange));
    }

    // ---- names and looks ----

    [Fact]
    public void TheLevelComesFirstThenTheFileThenTheName()
    {
        Do("level-new");
        Box("crate", "wood");
        var guess = ColorOf("wood");
        Do("material-make", new { name = "wood" });
        Assert.Equal(guess, ColorOf("wood"));

        Set("wood", "surface.color=#112233");
        Assert.Equal("#112233", ColorOf("wood"));
        Do("level-edit", new { operations = new { op = "set_material_color", material = "wood", color = "#445566" } });
        Assert.Equal("#445566", ColorOf("wood"));
        Do("level-edit", new { operations = new { op = "set_material_color", material = "wood", color = "" } });
        Assert.Equal("#112233", ColorOf("wood"));
        Set("wood", "surface.color=");
        Assert.Equal(guess, ColorOf("wood"));
        Assert.DoesNotContain("color", Text("wood"));
    }

    [Fact]
    public void AColourInAPrefabComesBeforeTheFile()
    {
        Do("level-new");
        Box("door", "wood");
        Do("level-edit", new { operations = new { op = "set_material_color", material = "wood", color = "#445566" } });
        Do("level-edit", new { operations = new { op = "make_prefab", objects = new[] { "door" }, prefab = "door" } });
        Do("level-edit", new { operations = new { op = "set_material_color", material = "wood", color = "" } });
        Do("material-make", new { name = "wood", values = new[] { "surface.color=#112233" } });
        Assert.Equal("#445566", ColorOf("wood"));
    }

    [Theory]
    [InlineData("wood", "materials/wood.material")]
    [InlineData("roof/red tiles", "materials/roof/red tiles.material")]
    [InlineData("木", "materials/木.material")]
    public void ANameLeadsToAFileAndBack(string name, string path)
    {
        Do("material-make", new { name });
        Assert.True(File.Exists(Full(path)));
        Assert.Equal(name, MaterialFiles.NameOf(path));
        Assert.Equal(path, Materials.Find(name)!.Path);
        Assert.Equal(name, Assert.Single(Materials.All).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" wood")]
    [InlineData("../levels/wood")]
    [InlineData("/etc/wood")]
    [InlineData("a//b")]
    [InlineData(".git/wood")]
    [InlineData("a\\b")]
    [InlineData("what?")]
    [InlineData("con/x")]
    public void ANameThatCannotBeAFileIsRefusedButLooksAsBefore(string name)
    {
        Fail("material-make", new { name });
        Assert.Empty(Directory.GetFiles(_folder, "*.material", SearchOption.AllDirectories));
        Do("level-new");
        Assert.Equal(Palette.Guess(name).ToString(), ColorOf(name));
    }

    // ---- parts ----

    [Fact]
    public void AModuleReadsItsPartAndAMaterialWithoutItDoesNotHaveIt()
    {
        Do("level-new");
        Box("a", "wood");
        Box("b", "stone");
        Do("material-make", new { name = "wood", values = new[] { "fire.burns=0.7" } });
        Do("material-make", new { name = "stone" });
        Assert.Equal("wood 0.7 3", Encoding.UTF8.GetString(_host.Export.Export(Current, "fire").Files[0].Content));
        Do("material-remove-part", new { name = "wood", part = "fire" });
        Assert.Equal("", Encoding.UTF8.GetString(_host.Export.Export(Current, "fire").Files[0].Content));
        Assert.DoesNotContain("fire", Text("wood"));
    }

    [Fact]
    public void ThePartsOfModulesAreDescribed()
    {
        var parts = Materials.Parts;
        Assert.Equal(["surface", "fire", "matter"], parts.Select(part => part.Name));
        Assert.Equal(["image", "color", "width", "height", "normal", "roughness", "metalness", "glow", "transparency"], parts[0].Values.Select(value => value.Name));
        var fire = parts[1];
        Assert.Equal(("Fire", "How it behaves in a fire.", "Fluint.Levels.Tests.Extension", null), (fire.Title, fire.Description, fire.Module, fire.Problem));
        Assert.Equal((ValueKind.WholeNumber, "3", 1, "s"), (fire.Values[1].Kind, fire.Values[1].Default, fire.Values[1].Min, fire.Values[1].Unit));

        var shown = Do("material-parts", new { part = "fire" }).GetProperty("parts")[0].GetProperty("values")[0];
        Assert.Equal(("burns", "number", 1), (shown.GetProperty("name").GetString(), shown.GetProperty("type").GetString(), shown.GetProperty("max").GetInt32()));
        Assert.Contains("surface, fire", Fail("material-parts", new { part = "water" }));
    }

    [Theory]
    [InlineData("fire.burns=7", "from 0 to 1")]
    [InlineData("fire.burns=NaN", "from 0 to 1")]
    [InlineData("fire.seconds=1e999", "at least 1")]
    [InlineData("fire.heat=1", "It has: burns, seconds")]
    [InlineData("water.depth=1", "There are: surface, fire")]
    [InlineData("fire=1", "is a part")]
    [InlineData("burns", "There are: surface, fire")]
    [InlineData("surface.color=red", "#7fa650")]
    [InlineData("surface.width=0", "from 0.001 to 1000")]
    [InlineData("surface.image=../../secret.png", "not inside the project")]
    [InlineData("surface.image=/etc/passwd.png", "not inside the project")]
    [InlineData("surface.image=run.sh", ".png or .jpg")]
    [InlineData("surface.image=textures/none.png", "no file \"textures/none.png\"")]
    public void AWrongValueIsRefusedAndTheMessageSaysWhatIsRight(string value, string message)
    {
        Do("material-make", new { name = "wood" });
        var text = Text("wood");
        Assert.Contains(message, Fail("material-set", new { name = "wood", values = new[] { "surface.height=3", value } }));
        Assert.Equal(text, Text("wood"));
    }

    [Fact]
    public void AnImageIsStoredAndWatched()
    {
        Directory.CreateDirectory(Full("textures"));
        File.WriteAllBytes(Full("textures/wood.png"), [1]);
        Do("material-make", new { name = "wood", values = new[] { "surface.image=textures/wood.png", "surface.color=#112233" } });
        Assert.Equal("textures/wood.png", Materials.Find("wood")!.Surface.Image);
        Assert.Empty(Materials.Find("wood")!.Problems);

        // Missing: the colour still works.
        File.Delete(Full("textures/wood.png"));
        WaitFor(() => Materials.Find("wood")!.Problems.Count > 0);
        Assert.Contains("textures/wood.png", Assert.Single(Materials.Find("wood")!.Problems));
        Assert.Equal("#112233", Materials.Find("wood")!.Surface.Color.ToString());
        File.WriteAllBytes(Full("textures/wood.png"), [1]);
        WaitFor(() => Materials.Find("wood")!.Problems.Count == 0);
    }

    // ---- files from outside ----

    [Fact]
    public void AChangeFromOutsideIsFollowed()
    {
        Do("level-new");
        Outside("wood", File1("\"surface\": {\"color\": \"#112233\"}"));
        Assert.Equal("#112233", ColorOf("wood"));
        Outside("wood", File1("\"surface\": {\"color\": \"#112234\"}")); // The same size, and maybe within the same tick of the clock.
        Assert.Equal("#112234", ColorOf("wood"));
        Outside("wood", null);
        Assert.Equal(Palette.Guess("wood").ToString(), ColorOf("wood"));
        Assert.False(Current.IsModified);
    }

    [Fact]
    public void WhatDidNotChangeIsNotReadAgain()
    {
        Do("material-make", new { name = "wood" });
        Do("material-make", new { name = "stone" });
        var (wood, version) = (Materials.Find("wood"), Materials.Version);
        Do("file-write", new { path = "notes.txt", content = "x" });
        Assert.Same(wood, Materials.Find("wood"));
        Assert.Equal(version, Materials.Version);
        Set("stone", "surface.width=2");
        Assert.Same(wood, Materials.Find("wood"));
        Assert.True(Materials.Version > version);
    }

    public static TheoryData<string, string> DamagedFiles => new()
    {
        { "", "line 1" },
        { "{", "line 1" },
        { "[]", "not a material" },
        { "null", "not a material" },
        { "{}", "not a material" },
        { "{\"fluint_material\": \"1\"}", "not a material" },
        { "{\"fluint_material\": 2}", "another version" },
        { "{\"fluint_material\": 1e999}", "another version" },
        { "{\"fluint_material\": 1, \"fire\": {}, \"fire\": {}}", "twice" },
        { "{\"fluint_material\": 1, \"\": {}}", "empty" },
        { "{\"fluint_material\": 1, \"\\ud800\": {}}", "not text" },
        { "{\n\"fluint_material\": 1,\n\"fire\": {\"burns\": NaN}}", "line 3" },
        { "{\n\"fluint_material\": 1\n<<<<<<< HEAD\n}", "merge conflict at line 3" },
        { "{\"fluint_material\": 1, \"deep\": " + new string('[', 5000) + new string(']', 5000) + "}", "depth" },
        { "{\"fluint_material\": 1, \"long\": \"" + new string('x', 70_000) + "\"}", "larger than 64 KB" }
    };

    [Theory]
    [MemberData(nameof(DamagedFiles))]
    public void ADamagedFileLooksAsIfItWasNotThereAndSaysWhy(string text, string reason)
    {
        Do("level-new");
        Box("crate", "wood");
        Outside("wood", text);
        var material = Materials.Find("wood")!;
        Assert.True(material.IsDamaged);
        Assert.Contains(reason, Assert.Single(material.Problems));
        Assert.Contains("materials/wood.material", material.Problems[0]);
        Assert.InRange(material.Problems[0].Length, 1, 300);
        Assert.Equal(Palette.Guess("wood").ToString(), ColorOf("wood"));
        Assert.False(material.TryGet(out MaterialSurface _));

        // A change would lose what is in it.
        Fail("material-set", new { name = "wood", values = new[] { "surface.color=#112233" } });
        Assert.Equal(text, Text("wood"));

        var finding = Assert.Single(Do("level-check").GetProperty("findings").EnumerateArray().ToList(), item => item.GetProperty("rule").GetString() == "material");
        Assert.Equal("crate", finding.GetProperty("objects")[0].GetString());
        if (text.Length < 65_536) // It would have to be kept in memory to bring it back.
        {
            Do("material-delete", new { name = "wood", break_links = true });
        }
    }

    [Fact]
    public void ABinaryFileIsDamagedToo()
    {
        OutsideBytes("wood", [0xff, 0xfe, 0, 1]);
        Assert.Contains("UTF-8", Assert.Single(Materials.Find("wood")!.Problems));
    }

    [Theory]
    [InlineData("\"surface\": {\"color\": \"#112233\", \"image\": \"../../../etc/passwd.png\"}", "not inside the project")]
    [InlineData("\"surface\": {\"color\": \"#112233\", \"width\": 1e300}", "from 0.001 to 1000")]
    [InlineData("\"surface\": {\"color\": \"#112233\", \"width\": -1}", "from 0.001 to 1000")]
    [InlineData("\"surface\": {\"color\": \"#112233\", \"color\": \"#112233\"}", "twice")]
    [InlineData("\"surface\": [1]", "not a group")]
    [InlineData("\"surface\": 5", "not a group")]
    public void APartWithAMistakeIsNotUsedButTheOthersAre(string surface, string reason)
    {
        Do("level-new");
        Outside("wood", File1(surface + ", \"fire\": {\"burns\": 1}"));
        var material = Materials.Find("wood")!;
        Assert.False(material.IsDamaged);
        Assert.Contains(reason, Assert.Single(material.Problems));
        Assert.Equal(Palette.Guess("wood").ToString(), ColorOf("wood"));
        Assert.Equal(1, material.Parts["fire"] is { } fire ? JsonDocument.Parse(fire).RootElement.GetProperty("burns").GetInt32() : 0);
        Set("wood", "fire.seconds=8");
        Assert.Contains(reason, Assert.Single(Materials.Find("wood")!.Problems));
    }

    [Fact]
    public void FilesOutsideTheFolderAndLinksAreNotMaterials()
    {
        File.WriteAllText(Full("wood.material"), File1(""));
        Directory.CreateDirectory(Full("materials"));
        File.CreateSymbolicLink(Full("materials/link.material"), Full("wood.material"));
        Outside("stone", File1(""));
        Assert.Equal(["stone"], Materials.All.Select(material => material.Name));
        Assert.Contains("not used", Do("file-write", new { path = "wood.material", content = "x", overwrite = true }).GetProperty("notes")[1].GetString());
    }

    [Fact]
    public void TooManyFilesAreSaid()
    {
        Directory.CreateDirectory(Full("materials"));
        for (var i = 0; i < 1001; i++)
        {
            File.WriteAllText(Full($"materials/m{i:0000}.material"), File1(""));
        }

        WaitFor(() => Materials.All.Count == 1000);
        Assert.Contains("1000", Materials.Problem);
        Assert.Contains("1000", Do("materials").GetProperty("problem").GetString());
    }

    // ---- undo ----

    [Fact]
    public void EveryChangeCanBeTakenBackByAnybody()
    {
        Do("material-make", new { name = "wood", values = new[] { "fire.burns=0.5" } });
        var first = Text("wood");
        Set("wood", "fire.burns=0.6");
        Do("material-remove-part", new { name = "wood", part = "fire" });
        var third = Text("wood");
        Do("material-delete", new { name = "wood" });
        Assert.Null(Materials.Find("wood"));
        Assert.Contains("ann", Materials.LastChange!.Text);

        Do("material-undo");
        Assert.Equal(third, Text("wood"));
        var change = Materials.Undo("Somebody else");
        Assert.True(change.IsUndo);
        Assert.Contains("burns", Text("wood"));
        Do("material-undo");
        Assert.Equal(first, Text("wood"));
        Do("material-undo");
        Assert.Null(Materials.Find("wood"));
        Assert.False(File.Exists(Full("materials/wood.material")));
        Assert.Contains("no change", Fail("material-undo"));
    }

    [Fact]
    public void UndoNeverOverwritesWhatAnotherProgramWrote()
    {
        Do("material-make", new { name = "stone" });
        Do("material-make", new { name = "wood" });
        var mine = File1("\"surface\": {\"color\": \"#010203\"}");
        Outside("wood", mine);
        Assert.Contains("changed by something else", Fail("material-undo"));
        Assert.Equal(mine, Text("wood"));
        Do("material-undo"); // The one before is not blocked by it.
        Assert.Null(Materials.Find("stone"));
        Assert.Equal(mine, Text("wood"));
    }

    [Fact]
    public void TheHistoryOutlivesTheModule()
    {
        Do("material-make", new { name = "wood" });
        using var next = new TestHost("base-materials", _host.Workspace);
        next.Packet.GetSingleton<IMaterials>().Undo("ann");
        Assert.Null(next.Packet.GetSingleton<IMaterials>().Find("wood"));
        Assert.False(File.Exists(Full("materials/wood.material")));
    }

    // ---- who uses it ----

    [Fact]
    public void AMaterialThatIsUsedIsNotDeletedMovedOrRenamedByAccident()
    {
        Do("material-make", new { name = "roof/tiles" });
        Do("level-new");
        Box("roof", "roof/tiles");
        Assert.Contains("a level that was never saved", Fail("material-delete", new { name = "roof/tiles" }));
        Do("level-save", new { file = "house" });
        Assert.Equal(["levels/house.level"], Do("material", new { name = "roof/tiles" }).GetProperty("used_in").EnumerateArray().Select(item => item.GetString()));
        Do("level-close");

        Assert.Contains("levels/house.level", Fail("material-delete", new { name = "roof/tiles" }));
        Assert.Contains("levels/house.level", Fail("file-delete", new { path = "materials/roof/tiles.material" }));
        Assert.Contains("levels/house.level", Fail("file-delete", new { path = "materials" }));
        Assert.Contains("break_links", Fail("file-move", new { from = "materials/roof/tiles.material", to = "materials/tiles.material" }));
        Assert.Contains("break_links", Fail("file-move", new { from = "materials/roof", to = "materials/roofs" }));

        Do("material-make", new { name = "other" });
        Do("material-delete", new { name = "other" });
        Do("material-delete", new { name = "roof/tiles", break_links = true });
        Assert.Contains("no material \"roof/tiles\"", Fail("material-delete", new { name = "roof/tiles", break_links = true }));
    }

    [Fact]
    public void PrefabsAndDamagedLevelsCountAsUsers()
    {
        Do("material-make", new { name = "wood" });
        Do("level-new");
        Box("door", "wood");
        Do("level-edit", new { operations = new { op = "make_prefab", objects = new[] { "door" }, prefab = "door" } });
        Do("level-close", new { discard = true });
        File.WriteAllText(Full("levels/broken.level").Replace("levels/", ""), "<<<<<<< HEAD\n{\"material\":\"wood\"}");
        var users = _host.Packet.GetSingleton<ILevelLinks>().UsersOf("materials/wood.material");
        Assert.Equal(["broken.level", "prefabs/door.prefab"], users.Select(user => user.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void RemovingItFromAnOpenLevelDoesNotCountUntilThatIsSaved()
    {
        Do("material-make", new { name = "wood" });
        Do("level-new");
        Box("crate", "wood");
        Do("level-save", new { file = "house" });
        Do("level-edit", new { operations = new { op = "delete", objects = new[] { "crate" } } });
        var user = Assert.Single(_host.Packet.GetSingleton<ILevelLinks>().UsersOf("materials/wood.material"));
        Assert.Same(Current, user.Document);
        Do("level-save");
        Do("material-delete", new { name = "wood" });
    }

    // ---- from a level ----

    [Fact]
    public void TheColoursOfALevelBecomeFilesAndItLooksTheSame()
    {
        Do("material-make", new { name = "same", values = new[] { "surface.color=#010101" } });
        Do("material-make", new { name = "other", values = new[] { "surface.color=#020202" } });
        Do("level-new");
        string[] names = ["wood", "stone", "same", "other", "what?"];
        foreach (var name in names)
        {
            Box($"box of {name.Trim('?')}", name);
            Do("level-edit", new { operations = new { op = "set_material_color", material = name, color = name == "wood" ? "#aa0000" : "#010101" } });
        }

        var (looks, other) = (names.Select(ColorOf).ToList(), Text("other"));
        var answer = Do("materials-from-level");
        Assert.Equal(["stone", "wood"], answer.GetProperty("made").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(["same"], answer.GetProperty("shared").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(2, answer.GetProperty("kept").GetArrayLength());
        Assert.Equal(looks, names.Select(ColorOf));
        Assert.Equal(other, Text("other"));
        Assert.Equal(["other", "what?"], names.Where(name => Current.ColorSetFor(name) != null));
        Assert.Contains("#aa0000", Text("wood"));

        // One step in the level and one for the files, and it looks the same all the time.
        Do("level-history", new { @do = "undo" });
        Assert.All(names, name => Assert.NotNull(Current.ColorSetFor(name)));
        Assert.Equal(looks, names.Select(ColorOf));
        Do("material-undo");
        Assert.Equal(["other", "same"], Materials.All.Select(material => material.Name));
        Assert.Equal(looks, names.Select(ColorOf));
    }

    [Fact]
    public void AColourThatAPrefabGivesDifferentlyStaysInTheLevel()
    {
        Do("level-new");
        Box("door", "wood");
        Do("level-edit", new { operations = new { op = "set_material_color", material = "wood", color = "#445566" } });
        Do("level-edit", new { operations = new { op = "make_prefab", objects = new[] { "door" }, prefab = "door" } });
        Do("level-edit", new { operations = new { op = "set_material_color", material = "wood", color = "#112233" } });
        var answer = Do("materials-from-level");
        Assert.Contains("prefab", Assert.Single(answer.GetProperty("kept").EnumerateArray().ToList()).GetString());
        Assert.Equal("#112233", ColorOf("wood"));
        Assert.Empty(Materials.All);
    }

    // ---- exports ----

    [Fact]
    public void AnExportHasTheColourAndThePartsOfTheFile()
    {
        Do("level-new");
        Box("crate", "wood");
        Outside("wood", File1("\"surface\": {\"color\": \"#ff0000\"}, \"fire\": {\"burns\": 0.7}, \"unknown_to_all\": {\"a\": [1, {\"b\": null}]}"));
        var files = _host.Export.Export(Current, "gltf").Files;
        var material = JsonDocument.Parse(files.First(file => file.Name.EndsWith(".gltf", StringComparison.Ordinal)).Content).RootElement.GetProperty("materials")[0];
        Assert.Equal(1, material.GetProperty("pbrMetallicRoughness").GetProperty("baseColorFactor")[0].GetDouble());
        var extras = material.GetProperty("extras");
        Assert.Equal(0.7, extras.GetProperty("fire").GetProperty("burns").GetDouble());
        Assert.Equal("#ff0000", extras.GetProperty("fluint_surface").GetProperty("color").GetString());
        Assert.Equal(2, extras.GetProperty("unknown_to_all").GetProperty("a").GetArrayLength());

        var glb = _host.Export.Export(Current, "glb").Files[0].Content;
        Assert.NotNull(SharpGLTF.Schema2.ModelRoot.ParseGLB(glb));
        Assert.Contains("Kd 1", Encoding.UTF8.GetString(_host.Export.Export(Current, "obj").Files[1].Content));
    }

    // ---- commands ----

    [Fact]
    public void ReadingIsReadAndChangingIsWrite()
    {
        var access = _gateway.List(Ann).Where(command => command.Descriptor.Name.StartsWith("material", StringComparison.Ordinal))
            .ToDictionary(command => command.Descriptor.Name, command => command.Descriptor.Access);
        Assert.Equal(["material", "material-parts", "materials"], access.Where(item => item.Value == CommandAccess.Read).Select(item => item.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["material-delete", "material-make", "material-remove-part", "material-set", "material-undo", "materials-from-level"],
            access.Where(item => item.Value == CommandAccess.Write).Select(item => item.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AMaterialIsShownWithEverythingAlsoWhatNobodyKnows()
    {
        Outside("wood", File1("\"fire\": {\"burns\": 0.7}, \"unknown_to_all\": {\"a\": 1}"));
        var shown = Do("material", new { name = "wood" });
        Assert.Equal(0.7, shown.GetProperty("parts").GetProperty("fire").GetProperty("burns").GetDouble());
        Assert.Equal("unknown_to_all", Assert.Single(shown.GetProperty("parts_of_missing_modules").EnumerateArray().ToList()).GetString());
        Assert.False(shown.TryGetProperty("problems", out _));
        Assert.Contains("No loaded module", Fail("material-set", new { name = "wood", values = new[] { "unknown_to_all.a=2" } }));
        Do("material-remove-part", new { name = "wood", part = "unknown_to_all" });
        Assert.DoesNotContain("unknown", Text("wood"));

        // Only a name: it has a colour, but no file.
        var guessed = Do("material", new { name = "stone" });
        Assert.False(guessed.TryGetProperty("file", out _));
        Assert.True(guessed.GetProperty("is_color_guessed").GetBoolean());
    }

    [Fact]
    public void AnExistingFileIsNeverReplaced()
    {
        Do("material-make", new { name = "wood" });
        var text = Text("wood");
        Assert.Contains("already", Fail("material-make", new { name = "wood", values = new[] { "surface.color=#000000" } }));
        Assert.Contains("Wood", Fail("material-make", new { name = "Wood" }), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(text, Text("wood"));
    }

    [Fact]
    public void OpeningALevelSaysWhatIsWrongWithItsMaterials()
    {
        Do("level-new");
        Box("crate", "wood");
        Do("level-save", new { file = "house" });
        Outside("wood", File1("\"fire\": {\"burns\": 7}"));
        Outside("stone", "broken, but not used");
        var problem = Assert.Single(Do("level-open", new { level = "house" }).GetProperty("material_problems").EnumerateArray().ToList()).GetString();
        Assert.Equal("\"materials/wood.material\": fire.burns cannot be 7. It has to be a number from 0 to 1. The part \"fire\" is not used.", problem);
    }

    [Fact]
    public void ALevelCannotBringAPartOfAMaterial()
    {
        Do("level-new");
        Box("crate", "wood");
        Do("level-save", new { file = "house" });
        var text = File.ReadAllText(Full("levels/house.level"));
        var strange = text.Replace("\"fluint.solid\"", "\"material.surface\":{\"width\":-5},\"fluint.solid\"");
        File.WriteAllText(Full("levels/strange.level"), strange);
        var document = _host.Documents.Open("levels/strange.level");
        Assert.Empty(document.Objects().Where(entity => document.Registry.TryGet<MaterialSurface>(entity, out _)));
        _host.Documents.Save(document);
        Assert.Equal(strange.Split("material.surface")[1][..13], File.ReadAllText(Full("levels/strange.level")).Split("material.surface")[1][..13]);
    }
}
