//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The level commands, called through the gateway the way the console and AI agents call them.</summary>
public sealed class CommandTests : IDisposable
{
    private static readonly CommandCaller Ann = CommandCaller.Agent("ann", "1");
    private static readonly CommandCaller Bob = CommandCaller.Agent("bob", "2");

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-commands-").FullName;
    private readonly TestHost _host;
    private readonly ICommandGateway _gateway;

    public CommandTests()
    {
        _host = new TestHost("base-commands", new LevelWorkspace(_folder));
        _gateway = _host.Packet.GetSingleton<ICommandGateway>();
    }

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    private CommandResult Call(string name, object? arguments = null, CommandCaller? caller = null)
    {
        return _gateway.Invoke(caller ?? Ann, name, arguments == null ? default : JsonSerializer.SerializeToElement(arguments));
    }

    private JsonElement Do(string name, object? arguments = null, CommandCaller? caller = null)
    {
        var result = Call(name, arguments, caller);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return Assert.IsType<JsonElement>(result.Data);
    }

    private string Fail(string name, object? arguments = null)
    {
        var result = Call(name, arguments);
        Assert.Equal(CommandStatus.Failure, result.Status);
        return result.Message;
    }

    [Fact]
    public void AgentsAreOfferedAllLevelCommandsWithASchema()
    {
        var offered = _gateway.List(Ann).Where(command => command.Descriptor.Name.StartsWith("level", StringComparison.Ordinal)).ToList();
        Assert.Equal(["level", "level-close", "level-compare", "level-describe", "level-edit", "level-export", "level-grid", "level-history",
            "level-in-box", "level-new", "level-open", "level-operations", "level-picture", "level-raycast", "level-run", "level-save"],
            offered.Select(command => command.Descriptor.Name));
        Assert.All(offered, command =>
        {
            Assert.NotEmpty(command.InputSchema.GetRawText()); // Fails when a default cannot be written as JSON.
            Assert.All(command.Descriptor.Parameters, parameter => Assert.NotEmpty(parameter.Description));
        });
    }

    [Fact]
    public void AnAgentCanBuildLookAtSaveAndExportALevel()
    {
        Assert.Contains("level-new", Fail("level-describe"));
        Do("level-new");
        var made = Do("level-edit", new { operations = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")) });
        Assert.True(made.GetProperty("created").GetArrayLength() > 20);
        Assert.NotEmpty(made.GetProperty("created")[0].GetProperty("id").GetString()!);

        Assert.Contains("Name the objects", Fail("level-describe", new { geometry = true }));
        var pillar = Do("level-describe", new { objects = new[] { "pillar" }, geometry = true }).GetProperty("objects")[0];
        Assert.True(pillar.GetProperty("faces").GetArrayLength() > 3);
        var picture = Do("level-picture", new { view = "top", section = 1.5, focus = new[] { "hall" }, width = 300, height = 300 });
        Assert.Equal(Path.Combine(_folder, "pictures", "top.png"), picture.GetProperty("full_path").GetString());
        Assert.True(File.Exists(Path.Combine(_folder, "pictures", "top.png")));

        Assert.EndsWith("perspective.png", Do("level-picture").GetProperty("file").GetString());

        Do("level-save", new { file = "house.fluint" });
        Do("level-export");
        Assert.True(File.Exists(Path.Combine(_folder, "exports", "level.glb")));
        Assert.Contains("overwrite", Fail("level-export"));
        Do("level-export", new { overwrite = true });
        Assert.Contains("obj", Fail("level-export", new { format = "fbx" }));

        var status = Do("level");
        Assert.Equal("house.fluint", status.GetProperty("files")[0].GetString());
        Assert.Equal("batch", status.GetProperty("you").GetProperty("can_undo")[0].GetString());
    }

    [Fact]
    public void OperationsCanBeGivenAsJsonOrAsText()
    {
        Do("level-new");
        Do("level-edit", new { operations = new { op = "create_box", name = "a", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 } } });
        Do("level-edit", new { operations = new object[] { new { op = "translate", objects = new[] { "a" }, by = new[] { 1, 0, 0 } } } });
        Do("level-edit", new { operations = """{"op": "create_box", "name": "b", "min": [0,0,0], "max": [1,1,1]}""" });
        Assert.Equal(2, _host.Workspace.Current!.Objects().Count);
        var result = Call("level-edit", new { operations = 5 });
        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Contains("JSON object or list", result.Message);

        var schema = _gateway.List(Ann).Single(command => command.Descriptor.Name == "level-edit").InputSchema;
        Assert.Contains("object", schema.GetProperty("properties").GetProperty("operations").GetProperty("type").EnumerateArray().Select(type => type.GetString()));

        Assert.Equal("image/png", Call("level-picture").Image.MediaType);
    }

    [Fact]
    public void AFailedStepSaysWhichAndChangesNothing()
    {
        Do("level-new");
        var result = Call("level-edit", new { operations = """[{"op": "create_box", "min": [0,0,0], "max": [1,1,1]}, {"op": "translate", "objects": ["bx"], "by": [1,0,0]}]""" });
        Assert.Contains("step 1", result.Message);
        Assert.Contains("bx", result.Message);
        Assert.Equal("unknown_object", ((JsonElement)result.Data).GetProperty("error").GetProperty("code").GetString());
        Assert.Empty(_host.Workspace.Current!.Objects());
        Assert.Contains("create_box", Fail("level-operations", new { name = "nope" }));
    }

    [Fact]
    public void EveryCallerHasTheirOwnUndo()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1]}""" });
        Do("level-edit", new { operations = """{"op": "create_box", "name": "b", "min": [2,0,0], "max": [3,1,1]}""" }, Bob);
        Assert.Equal("a", Do("level-history", new { @do = "undo" }).GetProperty("deleted")[0].GetProperty("name").GetString());
        Assert.Contains("nothing", Fail("level-history", new { @do = "undo" }));
        Assert.Equal(["ann (1)", "bob (2)"], _host.Workspace.Current!.Sessions.Select(session => session.User));
        Assert.All(_host.Workspace.Current.Sessions, session => Assert.Equal(LevelUserKind.Agent, session.Kind));

        _gateway.Invoke(CommandCaller.Console, "level-grid", (string[])["0.5", "on"]);
        Assert.Equal(LevelUserKind.Console, _host.Workspace.Current.Sessions[2].Kind);
        Assert.True(_host.Workspace.Current.Sessions[2].Grid.Snap);
        Assert.False(_host.Workspace.Current.Sessions[0].Grid.Snap);
    }

    [Fact]
    public void UndoTellsAnAgentWhatItLeftAlone()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op": "create_box", "name": "wall", "min": [0,0,0], "max": [1,1,1]}""" });
        Do("level-edit", new { operations = """{"op": "translate", "objects": ["wall"], "by": [1,0,0]}""" });
        Do("level-edit", new { operations = """{"op": "translate", "objects": ["wall"], "by": [0,0,3]}""" }, Bob);
        var result = Call("level-history", new { @do = "undo" });
        Assert.Contains("Did not undo the move of wall: bob changed it after you.", result.Message);
        Assert.Contains("bob changed it", ((JsonElement)result.Data).GetProperty("warnings")[0].GetString());
    }

    [Fact]
    public void SeveralCallsCanBeOneUndoStep()
    {
        Do("level-new");
        Do("level-history", new { @do = "begin", label = "two boxes" });
        Do("level-edit", new { operations = """{"op": "create_box", "min": [0,0,0], "max": [1,1,1]}""" });
        Do("level-edit", new { operations = """{"op": "create_box", "min": [2,0,0], "max": [3,1,1]}""" });
        Do("level-history", new { @do = "commit" });
        Do("level-history", new { @do = "undo" });
        Assert.Empty(_host.Workspace.Current!.Objects());
    }

    [Fact]
    public void FilesStayInTheProjectFolderAndAreNotReplacedByAccident()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op": "create_box", "min": [0,0,0], "max": [1,1,1]}""" });
        foreach (var file in new[] { "../out.fluint", "/tmp/out.fluint", "a.txt" })
        {
            Fail("level-save", new { file });
        }

        Fail("level-picture", new { file = "../../x.png" });
        Fail("level-export", new { name = "../x" });
        Fail("level-run", new { file = "../x.json" });
        Fail("level-save");
        Do("level-save", new { file = "sub/a.fluint" });
        Do("level-save");

        Do("level-new");
        Assert.Contains("exists", Fail("level-save", new { file = "sub/a.fluint" }));
        Assert.Contains("open", Fail("level-save", new { file = "sub/a.fluint", overwrite = true }));
        Assert.Equal(1, Do("level-open", new { level = "sub/a.fluint" }).GetProperty("number").GetInt32()); // Not loaded twice.
        Do("level-edit", new { operations = """{"op": "create_box", "min": [2,0,0], "max": [3,1,1]}""" });
        Assert.Contains("unsaved", Fail("level-close"));
        Do("level-close", new { discard = true });
        Assert.Equal(1, Do("level-open", new { level = "sub/a.fluint" }).GetProperty("objects").GetInt32());
        Assert.DoesNotContain(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories), file => file.EndsWith(".tmp"));
    }

    [Fact]
    public void TheConsoleCanTypeEditsAndQuestions()
    {
        Assert.Equal(CommandStatus.Success, Type("level-new").Status);
        Assert.Equal(CommandStatus.Success, Type("""level-edit {"op": "create_box", "name": "crate", "min": [0,0,0], "max": [1,1,1]}""").Status);
        Assert.StartsWith("4 m: crate", Type("level-raycast --from 0.5 --from 5 --from 0.5 --direction 0 --direction -1 --direction 0").Message);
        Assert.Equal("crate", Type("level-in-box --min 0 --min 0 --min 0 --max 2 --max 2 --max 2").Message);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json"), Path.Combine(_folder, "two-rooms.json"));
        Assert.Equal(CommandStatus.Success, Type("level-run two-rooms.json").Status);
        Assert.Matches("m apart|touch|overlap", Type("level-compare crate pillar").Message);
        Assert.Contains("unknown_object", Type("level-compare crate nothing").Data.ToString());

        CommandResult Type(string line)
        {
            var words = line.Split(' ');
            return _gateway.Invoke(CommandCaller.Console, words[0], words[1..]);
        }
    }

    [Fact]
    public void CommandsSayWhatIsMissingWhenOtherModulesAreNotLoaded()
    {
        var command = _host.Packet.GetInstances<ICommand>().Single(item => item.Descriptor.Name == "level-new").GetType();
        var alone = (ICommand)command.GetConstructors()[0].Invoke([null, null]);
        var result = alone.Run(CommandBinder.FromTokens(alone.Descriptor, []));
        Assert.Contains("ILevelDocuments", result.Message);
    }
}
