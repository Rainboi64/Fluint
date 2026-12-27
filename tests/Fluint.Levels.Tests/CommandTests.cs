//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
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

    private LevelSession SessionOf(CommandCaller caller)
    {
        return _host.Workspace.Current!.Sessions.Single(session => session.User == caller.ToString());
    }

    private static void Points(LevelSession session, float x, float y, float z, string note = "")
    {
        var pointer = session.Work.Pointer!;
        Assert.True((pointer.Position - new Fluint.Layer.Mathematics.Vector3(x, y, z)).Length() < 1e-3f, $"{pointer.Position}");
        Assert.Equal(note, pointer.Note);
    }

    [Fact]
    public void AnAgentsPointerGoesToWhatItWorksOn()
    {
        Do("level-new");
        Do("level-describe");
        var ann = SessionOf(Ann); // Reading is enough to be here.
        Assert.Null(ann.Work.Pointer);

        Do("level-edit", new { operations = """[{"op":"create_box","name":"a","min":[0,0,0],"max":[2,2,2]},{"op":"create_box","name":"b","min":[8,0,0],"max":[10,2,2]}]""" });
        Points(ann, 5, 1, 1);
        Assert.Equal(2, ann.Work.Changed.Count);
        Do("level-edit", new { operations = """{"op":"translate","objects":["b"],"by":[0,3,0]}""" });
        Points(ann, 9, 4, 1);
        Do("level-describe", new { objects = (string[])["a"] });
        Points(ann, 1, 1, 1);
        Do("level-edit", new { operations = """{"op":"delete","objects":["b"]}""" });
        Points(ann, 9, 4, 1);
        Fail("level-edit", new { operations = """{"op":"delete","objects":["nothing"]}""" });
        Points(ann, 9, 4, 1);

        // Somebody else has a pointer of their own, and the console has none.
        Do("level-point", new { objects = (string[])["a"], note = "stairs\u202e here?\n" }, Bob);
        Points(SessionOf(Bob), 1, 1, 1, "stairs here?");
        Points(ann, 9, 4, 1);
        Do("level-edit", new { operations = """{"op":"translate","objects":["a"],"by":[0,3,0]}""" }, CommandCaller.Console);
        Assert.Null(SessionOf(CommandCaller.Console).Work.Pointer);
    }

    [Fact]
    public void PointingChangesNothingInTheLevelAndRefusesWhatIsNoPlace()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op":"create_box","name":"a","min":[0,0,0],"max":[2,2,2]}""" });
        var level = _host.Workspace.Current!;
        level.SavedRevision = level.Revision;
        var before = Level.State(level);
        Do("level-point", new { at = (float[])[1, 2, 3], note = new string('x', 500) });
        Assert.Equal(new string('x', LevelWork.LongestNote - 3) + "...", SessionOf(Ann).Work.Pointer!.Note);
        Assert.Equal(before, Level.State(level));
        Assert.False(level.IsModified);
        Assert.Single(SessionOf(Ann).History.Undo);

        // As it is typed in the console.
        Assert.Equal("Points at a: stairs here?.", _gateway.Invoke(Ann, "level-point", (string[])["a", "--note", "stairs here?"]).Message);
        Assert.Equal("Points at 1 2 3.", _gateway.Invoke(Ann, "level-point", (string[])["--at", "1", "--at", "2", "--at", "3"]).Message);

        Fail("level-point");
        Fail("level-point", new { objects = (string[])["a"], at = (float[])[1, 2, 3] });
        Fail("level-point", new { objects = (string[])["nothing"] });
        Fail("level-point", new { at = (float[])[1e9f, 0, 0] });
        Points(SessionOf(Ann), 1, 2, 3); // What failed moved nothing.
        SessionOf(Ann).Work.PointAt(new Fluint.Layer.Mathematics.Vector3(float.NaN, 0, 0)); // Ignored.
        Assert.Equal(1, SessionOf(Ann).Work.Pointer!.Position.X);
    }

    [Fact]
    public void AnAgentCanReadWhereThePersonPointsAndLooks()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op":"create_box","name":"crate","min":[0,0,0],"max":[2,2,2]}""" });
        var level = _host.Workspace.Current!;
        var map = _host.Workspace.Map;
        map.IsOpen = true;
        var person = map.SessionIn(level);
        person.Cameras["1"] = new LevelCamera(new(1, 0, 2), new(1, 0, 2), 0.02f);
        map.Panes["1"] = new(new(0, 0), new(500, 400));
        person.Work.PointAt(new(1.23441f, 0, 1), null, LevelView.Top, level.IdOf(level.FindByName("crate").Single()));

        var result = Call("level");
        var other = ((JsonElement)result.Data!).GetProperty("others")[0];
        var pointing = other.GetProperty("pointing");
        Assert.Equal("crate", pointing.GetProperty("object").GetString());
        Assert.Equal("[1.234,0,1]", pointing.GetProperty("at").GetRawText());
        Assert.Equal(("top", "y"), (pointing.GetProperty("view").GetString(), pointing.GetProperty("unknown").GetString()));
        Assert.Equal(("top", 10), (other.GetProperty("looking").GetProperty("view").GetString(), other.GetProperty("looking").GetProperty("width").GetInt32()));
        Assert.Contains("Pointed at crate, 1.23 0 1 (y is unknown) in the top view 0 s ago.", result.Message);
        Assert.Contains("Looks at 1 0 2 in the top view.", result.Message);
    }

    [Fact]
    public void AnAgentCanReadWhereThePeopleOfASharedLevelPoint()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op":"create_box","name":"crate","min":[0,0,0],"max":[2,2,2]}""" });
        var level = _host.Workspace.Current!;
        var crate = level.IdOf(level.FindByName("crate").Single());
        level.Sharing = new LevelSharing(LevelSharingState.Hosting, LevelSharing.HostNumber);
        var presence = new LevelPresence([crate], "perspective", new LevelCamera(new(9, 9, 9), new(1, 1, 1), 1));
        level.Sharing.SetPeople([new LevelPerson { Number = 1, Name = "Hana", Color = "#ffffff" }, new LevelPerson
        {
            Number = 2, Name = "Ben", Color = "#ffffff", Presence = presence with { Pointer = new LevelPointer(new(1, 2, 1), LevelWork.Now) { Object = crate, View = LevelView.Perspective } }
        }], false);

        var answer = Call("level").Message;
        Assert.Contains("Ben (person) also works here and has selected: crate. Pointed at crate, 1 2 1 in the 3D view 0 s ago. Looks at 1 1 1 from 9 9 9 in the 3D view.", answer);
        Assert.DoesNotContain("Hana", answer);
        Assert.DoesNotContain("Ben's agent", answer);
    }

    [Fact]
    public void AgentsAreOfferedAllLevelCommandsWithASchema()
    {
        var offered = _gateway.List(Ann).Where(command => command.Descriptor.Name.StartsWith("level", StringComparison.Ordinal)).ToList();
        Assert.Equal(["level", "level-accept", "level-check", "level-close", "level-compare", "level-describe", "level-edit", "level-export", "level-grid", "level-history",
            "level-in-box", "level-new", "level-open", "level-operations", "level-picture", "level-point", "level-raycast", "level-repair", "level-run", "level-save"],
            offered.Select(command => command.Descriptor.Name));
        Assert.All(offered, command =>
        {
            Assert.NotEmpty(command.InputSchema.GetRawText()); // Fails when a default cannot be written as JSON.
            Assert.All(command.Descriptor.Parameters, parameter => Assert.NotEmpty(parameter.Description));
        });
    }

    [Fact]
    public void LevelCheckListsFindingsAndTakesOtherLimits()
    {
        Do("level-new");
        Do("level-edit", new
        {
            operations = """[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1]}, {"op": "create_box", "name": "b", "min": [0.5,0,0], "max": [2,1,1]}, {"op": "create_box", "name": "c", "min": [0,5,0], "max": [1,6,1]}]"""
        });
        var all = Do("level-check");
        Assert.Equal(2, all.GetProperty("count").GetInt32());
        Assert.Equal(1, all.GetProperty("by_rule").GetProperty("floating").GetInt32());
        Assert.Equal("a and b share 0.5 m³.", all.GetProperty("findings")[1].GetProperty("message").GetString());
        Assert.Equal(1, Do("level-check", new { rules = new[] { "overlap" } }).GetProperty("count").GetInt32());
        Assert.Equal(1, Do("level-check", new { objects = new[] { "c" } }).GetProperty("count").GetInt32());
        Assert.Equal(1, Do("level-check", new { set = new[] { "overlap.volume=0.6" } }).GetProperty("count").GetInt32());
        Assert.Contains("name=value", Fail("level-check", new { set = new[] { "overlap.volume" } }));
        Assert.Contains("door.min_width", Do("level-check", new { explain = true }).GetRawText());
    }

    [Fact]
    public void ProblemsAreRepairedOrAcceptedWithCommands()
    {
        Do("level-new");
        Do("level-edit", new
        {
            operations = """[{"op": "create_box", "name": "wall", "min": [0,0,0], "max": [9,3,0.2]}, {"op": "create_box", "name": "beam-1", "min": [1,2,0.1], "max": [1.2,2.2,3]}, {"op": "create_box", "name": "beam-2", "min": [3,2,0.1], "max": [3.2,2.2,3]}, {"op": "create_box", "name": "crate", "min": [5,0,2], "max": [6,1,3]}, {"op": "duplicate", "objects": ["crate"]}]"""
        });
        var found = Do("level-check", new { rules = new[] { "duplicate" } }).GetProperty("findings")[0];
        Assert.Equal("duplicate", found.GetProperty("code").GetString());
        Assert.Equal("remove_one", found.GetProperty("repairs")[0].GetProperty("id").GetString());

        Assert.Contains("overlap", Fail("level-repair", new { problem = "nothing" }));
        Assert.Contains("beam-2", Fail("level-repair", new { problem = "overlap" })); // There are two.
        Assert.Contains("level-accept", Fail("level-repair", new { problem = "overlap", objects = new[] { "beam-1" } }));
        Assert.Contains("remove_one", Fail("level-repair", new { problem = "duplicate", repair = "other" }));
        Do("level-repair", new { problem = "duplicate" });
        Assert.Contains("There are: overlap", Fail("level-repair", new { problem = "duplicate" }));

        Fail("level-accept", new { problem = "overlap" }); // It has to be said which.
        Assert.Equal(1, Do("level-accept", new { problem = "overlap", objects = new[] { "wall", "beam-1" } }).GetProperty("count").GetInt32());
        Assert.Equal(1, Do("level-accept", new { problem = "overlap", all = true }).GetProperty("count").GetInt32());
        var after = Do("level-check", new { rules = new[] { "overlap" } });
        Assert.Equal((0, 2), (after.GetProperty("count").GetInt32(), after.GetProperty("accepted").GetInt32()));
        Assert.Equal(2, Do("level-check", new { accepted = true }).GetProperty("count").GetInt32());
        Assert.Equal(1, Do("level-accept", new { problem = "overlap", objects = new[] { "beam-1" }, undo = true }).GetProperty("count").GetInt32());
        Do("level-history", new { @do = "undo" });
        Do("level-history", new { @do = "undo" });
        Assert.Equal(1, Do("level-check", new { rules = new[] { "overlap" } }).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task TheWindowGoesOnWhileALevelIsChecked()
    {
        using var host = new TestHost("base-materials", new LevelWorkspace(_folder));
        var gateway = host.Packet.GetSingleton<ICommandGateway>();
        var dispatcher = host.Packet.GetSingleton<IMainThreadDispatcher>();
        using var pump = dispatcher.BindToCurrentThread();
        var checking = Task.Run(() =>
        {
            Assert.Equal(CommandStatus.Success, gateway.Invoke(Ann, "level-new", default(JsonElement)).Status);
            Assert.Equal(CommandStatus.Success, gateway.Invoke(Ann, "level-edit", JsonSerializer.SerializeToElement(new
            {
                operations = """[{"op":"create_box","name":"a","min":[0,0,0],"max":[2,2,2]},{"op":"create_box","name":"b","min":[1,0,0],"max":[3,2,2]}]"""
            })).Status);
            return gateway.Invoke(Ann, "level-check", JsonSerializer.SerializeToElement(new { objects = (string[])["a"], rules = (string[])["thread", "overlap"] }));
        });
        while (!checking.IsCompleted)
        {
            pump.RunPending();
            Thread.Sleep(1);
        }

        var result = await checking;
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        Assert.Equal("overlap", Assert.IsType<JsonElement>(result.Data).GetProperty("findings").EnumerateArray().Select(finding => finding.GetProperty("rule").GetString()).Single());
        Assert.False(host.Workspace.Current!.IsCopy);
    }

    [Fact]
    public void AnAgentCanBuildLookAtSaveAndExportALevel()
    {
        Assert.Contains("level-new", Fail("level-describe"));
        Do("level-new");
        var made = Do("level-edit", new { operations = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")) });
        Assert.True(made.GetProperty("counts").GetProperty("created").GetInt32() > 20);
        Assert.InRange(made.GetRawText().Length, 100, 2000); // Short, whatever was built.
        Assert.NotEmpty(made.GetProperty("created")[0].GetProperty("id").GetString()!);

        Assert.Contains("Name the objects", Fail("level-describe", new { geometry = true }));
        var pillar = Do("level-describe", new { objects = new[] { "pillar" }, geometry = true }).GetProperty("objects")[0];
        Assert.True(pillar.GetProperty("faces").GetArrayLength() > 3);
        var picture = Do("level-picture", new { view = "top", section = 1.5, focus = new[] { "hall" }, width = 300, height = 300 });
        Assert.Equal(Path.Combine(_folder, "pictures", "top.png"), picture.GetProperty("full_path").GetString());
        Assert.True(File.Exists(Path.Combine(_folder, "pictures", "top.png")));

        Assert.EndsWith("perspective.png", Do("level-picture").GetProperty("file").GetString());
        Assert.EndsWith("left.png", Do("level-picture", new { view = "side" }).GetProperty("file").GetString()); // As it was called before.
        Assert.EndsWith("back.png", Do("level-picture", new { view = "back" }).GetProperty("file").GetString());
        Assert.EndsWith("perspective.png", Do("level-picture", new { view = "3d" }).GetProperty("file").GetString());

        Do("level-save", new { file = "house" });
        Do("level-export");
        Assert.True(File.Exists(Path.Combine(_folder, "exports", "level.glb")));
        Assert.Contains("overwrite", Fail("level-export"));
        Do("level-export", new { overwrite = true });
        Assert.Contains("obj", Fail("level-export", new { format = "fbx" }));
        Do("level-export", new { format = "obj", name = "cut", triangulate = true });
        Assert.All(File.ReadLines(Path.Combine(_folder, "exports", "cut.obj")).Where(line => line.StartsWith("f ", StringComparison.Ordinal)),
            line => Assert.Equal(4, line.Split(' ').Length));

        var status = Do("level");
        Assert.Equal("levels/house.level", status.GetProperty("files")[0].GetString());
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
        Assert.Contains("create_box", Fail("level-operations", new { names = new[] { "create_box", "nope" } }));
    }

    [Fact]
    public void EditsAnswerWithNamesAndCountsAndInFullOnRequest()
    {
        Do("level-new");
        var made = Do("level-edit", new { label = "a hall", operations = """[{"op": "create_room", "name": "hall", "min": [0,0,0], "max": [6,3,5]}, {"op": "create_box", "name": "crate", "min": [1,0,1], "max": [2,1,2]}]""" });
        Assert.Equal(["hall", "crate"], made.GetProperty("created").EnumerateArray().Select(item => item.GetProperty("name").GetString()));
        Assert.Equal(7, made.GetProperty("counts").GetProperty("created").GetInt32() - 1);
        Assert.Equal(6, made.GetProperty("created")[0].GetProperty("members").GetInt32());
        Assert.False(made.TryGetProperty("warnings", out _));
        Assert.Equal("a hall", Do("level").GetProperty("you").GetProperty("can_undo")[0].GetString());

        // All of a group changed: it is named instead of its parts. A single part is named itself.
        var moved = Do("level-edit", new { operations = """{"op": "translate", "objects": ["hall"], "by": [1, 0, 0]}""" });
        Assert.Equal("hall", Assert.Single(moved.GetProperty("changed").EnumerateArray()).GetProperty("name").GetString());
        moved = Do("level-edit", new { operations = """{"op": "translate", "objects": ["hall.floor"], "by": [1, 0, 0]}""" });
        Assert.Equal("hall.floor", Assert.Single(moved.GetProperty("changed").EnumerateArray()).GetProperty("name").GetString());

        var full = Do("level-edit", new { details = true, operations = """{"op": "translate", "objects": ["crate"], "by": [1, 0, 0]}""" });
        Assert.Equal(1, full.GetProperty("changed")[0].GetProperty("volume").GetDouble());

        var undone = Do("level-history", new { @do = "undo" });
        Assert.Equal("translate", undone.GetProperty("label").GetString());
        Do("level-history", new { @do = "undo" });
        Do("level-history", new { @do = "undo" });
        Assert.Equal("a hall", Do("level-history", new { @do = "undo" }).GetProperty("label").GetString());
    }

    [Fact]
    public void TheConsoleCanLabelAnEdit()
    {
        Do("level-new");
        var result = _gateway.Invoke(CommandCaller.Console, "level-edit", (string[])["--label", "one", "{\"op\":", "\"create_box\",", "\"min\":", "[0,0,0],", "\"max\":", "[1,1,1]}"]);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        Assert.Equal("one", _host.Workspace.Current!.Sessions.Single(session => session.Kind == LevelUserKind.Console).History.Undo[0].Label);
    }

    [Fact]
    public void ADescriptionIsASummaryUnlessAskedForMore()
    {
        Do("level-new");
        Do("level-edit", new { operations = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "two-rooms.json")) });
        Do("level-edit", new { operations = """{"op": "delete_faces", "object": "pillar", "faces": "up"}""" });
        var summary = Do("level-describe");
        Assert.True(summary.GetRawText().Length < 2500, summary.GetRawText());
        Assert.Contains("hall", summary.GetProperty("groups").EnumerateArray().Select(group => group.GetProperty("name").GetString()));
        Assert.Equal("pillar", summary.GetProperty("problems")[0].GetProperty("name").GetString());
        Assert.Equal(["pillar"], Names(new { problems = true }));
        Assert.All(Names(new { group = "hall" }), name => Assert.StartsWith("hall", name));
        Assert.All(Names(new { kind = "entity" }), name => Assert.DoesNotContain("wall", name));
        Assert.Equal(["hall.floor"], Names(new { group = "hall", name = "floor" }));
        Assert.Equal(["hall.floor"], Names(new { name = "hall.fl*" }));
        Assert.Contains("not a group", Fail("level-describe", new { group = "pillar" }));

        var line = Do("level-describe", new { name = "hall.floor" }).GetProperty("objects")[0];
        Assert.False(line.TryGetProperty("volume", out _));
        Assert.True(Do("level-describe", new { name = "hall.floor", full = true }).GetProperty("objects")[0].TryGetProperty("volume", out _));
        Assert.True(Do("level-describe", new { limit = 2, name = "*" }).GetProperty("not_listed").GetInt32() > 5);
        Assert.DoesNotContain("\"size\"", summary.GetRawText()); // Where 0.19999981 came from.

        IEnumerable<string> Names(object arguments)
        {
            return Do("level-describe", arguments).GetProperty("objects").EnumerateArray().Select(item => item.GetProperty("name").GetString()!);
        }
    }

    [Fact]
    public void SeveralOperationsAreExplainedAtOnceWithDefaults()
    {
        var two = Do("level-operations", new { names = new[] { "create_stairs", "set_material" } }).GetProperty("operations");
        Assert.Equal(2, two.GetArrayLength());
        var rises = two[0].GetProperty("parameters").EnumerateArray().Single(parameter => parameter.GetProperty("name").GetString() == "rises");
        Assert.Equal("\"north\"", rises.GetProperty("default").GetString());
        Assert.Equal(["north", "south", "east", "west"], rises.GetProperty("choices").EnumerateArray().Select(word => word.GetString()));
        Assert.Equal(_host.Editor.GetOperations().Count, Do("level-operations", new { names = new[] { "all" } }).GetProperty("operations").GetArrayLength());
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
    public void APrefabIsStartedEmptyAndALevelIsSavedAsOneWithoutBecomingIt()
    {
        const string box = """{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""";
        Do("level-new", new { prefab = true });
        Assert.True(_host.Workspace.Current!.IsPrefab);
        Assert.True(Do("level").GetProperty("open")[0].GetProperty("prefab").GetBoolean());
        Do("level-edit", new { operations = box });
        Assert.Equal("prefabs/door.prefab", Do("level-save", new { file = "door" }).GetProperty("file").GetString());
        Assert.True(_host.Workspace.Current!.IsPrefab);

        Do("level-new");
        var level = _host.Workspace.Current!;
        Do("level-edit", new { operations = box });
        Assert.False(level.IsPrefab);
        Assert.Contains("name", Fail("level-save", new { copy = true }));
        Assert.Contains("open as another", Fail("level-save", new { file = "door.prefab", copy = true }));
        Assert.Equal("prefabs/shed.prefab", Do("level-save", new { file = "shed.prefab", copy = true }).GetProperty("file").GetString());
        Assert.Same(level, _host.Workspace.Current);
        Assert.Equal((null, true), (level.Path, level.IsModified));
        Do("level-edit", new { operations = """{"op": "place_copy", "prefab": "shed", "position": [5,0,0]}""" });
        Assert.Contains("contains itself", Fail("level-save", new { file = "shed.prefab", copy = true, overwrite = true }));
        Do("level-save", new { file = "house" });
        Assert.Contains("itself", Fail("level-save", new { file = "house", copy = true }));
    }

    [Fact]
    public void FilesStayInTheProjectFolderAndAreNotReplacedByAccident()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op": "create_box", "min": [0,0,0], "max": [1,1,1]}""" });
        foreach (var file in new[] { "../out", "../out.level", "/tmp/out.level", "a.txt", "a.fluint" })
        {
            Fail("level-save", new { file });
        }

        Fail("level-picture", new { file = "../../x.png" });
        Fail("level-export", new { name = "../x" });
        Fail("level-run", new { file = "../x.json" });
        Fail("level-save");
        Do("level-save", new { file = "sub/a.level" });
        Do("level-save");

        Do("level-new");
        Assert.Contains("open", Fail("level-save", new { file = "sub/a.level" }));
        Assert.Contains("open", Fail("level-save", new { file = "sub/a.level", overwrite = true }));
        Assert.Equal(1, Do("level-open", new { level = "sub/a.level" }).GetProperty("number").GetInt32()); // Not loaded twice.
        Do("level-edit", new { operations = """{"op": "create_box", "min": [2,0,0], "max": [3,1,1]}""" });
        Assert.Contains("unsaved", Fail("level-close"));
        Do("level-close", new { discard = true });
        Assert.Equal(1, Do("level-open", new { level = "sub/a.level" }).GetProperty("objects").GetInt32());
        Do("level-new");
        Do("level-save", new { file = "b" });
        Do("level-close");
        Do("level-new");
        Assert.Contains("exists", Fail("level-save", new { file = "b" }));
        Assert.Equal("levels/b.level", Do("level-save", new { file = "b.level", overwrite = true }).GetProperty("file").GetString());
        Assert.DoesNotContain(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories), file => file.EndsWith(".tmp"));
    }

    [Fact]
    public void AnOldLevelIsOpenedByItsNameAndKeptWhenSaved()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""" });
        var file = Path.Combine(_folder, "house.fluint");
        OldLevelFile.Write(file, _host.Workspace.Current!);
        var bytes = File.ReadAllBytes(file);

        Assert.Equal("house.fluint", Do("level-open", new { level = "house" }).GetProperty("file").GetString());
        var saved = Call("level-save");
        Assert.Equal(CommandStatus.Success, saved.Status);
        Assert.Contains("old file house.fluint was left as it was", saved.Message);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(["levels/house.level", "house.fluint"], Do("level").GetProperty("files").EnumerateArray().Select(name => name.GetString()));

        Do("level-close");
        Assert.Equal("levels/house.level", Do("level-open", new { level = "house" }).GetProperty("file").GetString()); // The new one from now on.
        Assert.Contains("levels/house.level", Fail("level-open", new { level = "horse" }));
    }

    [Fact]
    public void ALevelThatChangedOnDiskIsNotOverwrittenSilently()
    {
        Do("level-new");
        Do("level-edit", new { operations = """{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""" });
        Do("level-save", new { file = "a" });
        var file = Path.Combine(_folder, "levels", "a.level");
        var first = File.ReadAllText(file);
        File.WriteAllText(file, first.Replace("\"box\"", "\"crate\""));

        Assert.True(Do("level").GetProperty("open")[0].GetProperty("changed_on_disk").GetBoolean());
        Do("level-edit", new { operations = """{"op": "translate", "objects": ["box"], "by": [1,0,0]}""" });
        var refused = Fail("level-save");
        Assert.Contains("changed or removed by something else", refused);
        Assert.Contains("overwrite", refused);
        Assert.Contains("reload", refused);
        Assert.Contains("crate", File.ReadAllText(file));
        Assert.True(Do("level-open", new { level = "a" }).GetProperty("changed_on_disk").GetBoolean());
        Assert.Single(_host.Workspace.Current!.FindByName("box")); // Still the open one.

        Do("level-open", new { level = "a", reload = true });
        Assert.Single(_host.Workspace.Documents);
        Assert.Single(_host.Workspace.Current!.FindByName("crate"));
        Assert.False(_host.Workspace.Current!.IsModified);

        File.WriteAllText(file, first);
        Fail("level-save");
        Do("level-save", new { overwrite = true });
        Assert.Contains("crate", File.ReadAllText(file));
        Do("level-save");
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
    public void MapLookListsAndChangesHowAViewDrawsTheLevel()
    {
        Do("level-new");
        Assert.Contains("No map editor", Fail("map-look"));
        _host.Workspace.Map.IsOpen = true;
        var all = Do("map-look");
        Assert.Equal(["lines", "sketch", "lines", "lines"], all.GetProperty("views").EnumerateArray().Select(view => view.GetProperty("look").GetString()));
        Assert.All(all.GetProperty("views").EnumerateArray(), view => Assert.False(view.GetProperty("is_finished").GetBoolean()));
        Assert.Contains("wireframe", all.GetProperty("looks").EnumerateArray().Select(look => look.GetProperty("name").GetString()));

        Do("map-look", new { view = "front", look = "Blueprint" });
        Assert.Equal("blueprint", _host.Workspace.Map.LookOf("3"));
        Assert.Equal("lines", _host.Workspace.Map.LookOf("1"));
        Do("map-look", new { look = "solid" }); // The view the mouse was in last.
        Assert.Equal("solid", _host.Workspace.Map.LookOf(_host.Workspace.Map.ActiveView));
        Assert.Contains("There are", Fail("map-look", new { look = "shiny" }));

        _host.Workspace.Map.LookProblems["sketch"] = "it is broken";
        Assert.Contains("it is broken", Do("map-look").GetRawText());
    }

    [Fact]
    public void MapCutOpensAViewWithAPlane_MovesItAndTurnsItRound()
    {
        Do("level-new");
        Do("level-edit", new { operations = """[{"op":"create_box","name":"a","min":[0,0,0],"max":[2,4,6]}]""" });
        _host.Workspace.Map.IsOpen = true;
        Assert.Contains("not cut", Text("map-cut"));
        Do("map-cut", new { view = "top", across = "y" }); // Through the middle, and what is above it is gone.
        Assert.Equal(new ViewSection(Vector3.UnitY, 2), _host.Workspace.Map.Views["1"].Section);
        Do("map-cut", new { view = "top", at = 1.3 });
        Assert.Equal(1.3f, _host.Workspace.Map.Views["1"].Section!.Value.Position, 1e-5f);
        Do("map-cut", new { view = "top", flip = true });
        Assert.Equal(new ViewSection(-Vector3.UnitY, -1.3f), _host.Workspace.Map.Views["1"].Section);
        Assert.Contains("less is cut away", Text("map-cut"));
        Assert.Contains("cut at y = 1.3 m", Text("map"));
        Do("map-cut", new { view = "front", across = "1 1 0", at = 0.5 });
        Assert.Null(_host.Workspace.Map.Views["3"].Section!.Value.Axis);
        Assert.Contains("no direction", Fail("map-cut", new { across = "w" }));
        Assert.Contains("not cut", Fail("map-cut", new { view = "left", at = 1 }));
        Do("map-cut", new { view = "top", across = "off" });
        Assert.Null(_host.Workspace.Map.Views["1"].Section);

        Do("map-look", new { view = "front", hidden = true });
        Assert.True(_host.Workspace.Map.Views["3"].ShowsHidden);
        Assert.NotNull(_host.Workspace.Map.Views["3"].Section);
        Do("map-look", new { view = "front", hidden = false });
        Assert.False(_host.Workspace.Map.Views["3"].ShowsHidden);

        Do("map-look", new { view = "front", quality = "best" });
        Assert.Equal(PictureQuality.Best, _host.Workspace.Map.Views["3"].Quality);
        Assert.Contains("best quality", Text("map-look"));
        Do("map-look", new { view = "front", exposure = "1.5" });
        Assert.Equal(1.5f, _host.Workspace.Map.Views["3"].Exposure);
        Assert.Contains("no brightness", Fail("map-look", new { view = "front", exposure = "bright" }));
        Assert.Equal(_host.Workspace.Map.Views["3"], MapViews.From(MapViews.StateOf(_host.Workspace.Map.Views["3"])));
    }

    [Fact]
    public void AnAgentLetsThePersonWalk_AndSetsHowLargeTheyAre()
    {
        Do("level-new");
        var map = _host.Workspace.Map;
        map.IsOpen = true;
        var view = map.FindView("3d")!;
        Assert.Contains("Nobody walks", Text("map-walk"));
        Do("map-walk", new { mode = "Flying" });
        Assert.Equal(MapWalk.Flying, map.Walks[view]);
        Do("map-walk", new { mode = "OnFoot", eyes = 1.2, step = 0.2 });
        Assert.Equal((MapWalk.OnFoot, 1.2f, 0.2f, 1.1f), (map.Walks[view], map.Walker.Eyes, map.Walker.StepHeight, map.Walker.JumpHeight));
        Assert.Contains("on foot", Text("map-walk")); // Asking changes nothing.
        Assert.Contains("cannot be", Fail("map-walk", new { eyes = 90 }));
        Assert.Contains("flat", Fail("map-walk", new { view = "top", mode = "Flying" }));
        Assert.Equal(1.2f, map.Walker.Eyes);
        Do("map-walk", new { mode = "Off" });
        Assert.Empty(map.Walks);
    }

    private string Text(string command)
    {
        return Call(command).Message;
    }

    [Fact]
    public void CommandsSayWhatIsMissingWhenOtherModulesAreNotLoaded()
    {
        var command = _host.Packet.GetInstances<ICommand>().Single(item => item.Descriptor.Name == "level-new").GetType();
        var alone = (ICommand)command.GetConstructors()[0].Invoke([null, null]);
        var result = alone.Run(CommandBinder.FromTokens(alone.Descriptor, []));
        Assert.Contains("ILevelDocuments", result.Message);
    }

    // ---- the person's Edit mode ----

    /// <summary>What the map editor would have: a person with a box on the screen.</summary>
    private LevelSession Screen()
    {
        Do("level-new");
        Do("level-edit", new { operations = """[{"op": "create_box", "name": "crate", "min": [0,0,0], "max": [1,1,1]}, {"op": "create_entity", "name": "lamp", "class": "light", "position": [2,2,2]}]""" });
        _host.Workspace.Map.IsOpen = true;
        return _host.Workspace.Map.SessionIn(_host.Workspace.Current!);
    }

    [Fact]
    public void AnAgentSeesWhatThePersonIsInsideOf()
    {
        var person = Screen();
        Assert.DoesNotContain("Inside of", Call("map").Message);
        Do("level-edit", new { operations = """[{"op": "group", "name": "furniture", "objects": ["crate"]}, {"op": "group", "name": "house", "objects": ["furniture", "lamp"]}]""" });
        person.Inside = person.Document.IdOf(person.Document.FindByName("furniture").Single());
        Assert.Contains("Inside of house > furniture.", Call("map").Message);
        Assert.Equal(["house", "furniture"], Do("map").GetProperty("inside").EnumerateArray().Select(name => name.GetString()));
        Do("level-history", new { @do = "undo" });
        Assert.Empty(person.PathInside()); // Its group is gone.
    }

    [Fact]
    public void AnAgentCanOpenPickMoveAndLeave_InThePersonsOwnSession()
    {
        var person = Screen();
        Assert.Contains("Select a block", Fail("map-edit"));
        Assert.Contains("not a block", Fail("map-edit", new { block = "lamp" }));

        Assert.Equal("crate", Do("map-edit", new { block = "crate", elements = "faces", pick = new[] { "up" } }).GetProperty("editing").GetString());
        Assert.Equal(ElementKind.Faces, person.Selection.Editing);
        Assert.Single(person.Selection.Faces);
        Assert.Contains("ann picked 1 face of crate", _host.Workspace.Map.Note!.Text);
        Assert.Null(_host.Workspace.Map.Note.Before!.Editing);
        Assert.Contains("1 face picked", Call("map").Message);

        Do("map-edit", new { by = new[] { 0, 1, 0 } });
        var crate = _host.Workspace.Current!.FindByName("crate").Single();
        Assert.Equal(2, _host.Workspace.Current.BoundsOf(crate)!.Value.Max.Y);
        Assert.Single(person.History.Undo); // The person can take it back.
        Assert.Null(_host.Workspace.Map.Note.Before);

        var picked = Do("map-edit", new { elements = "corners" }).GetProperty("picked");
        Assert.Equal(4, picked.GetArrayLength());
        Do("map-edit", new { pick = new[] { "none" } });
        Assert.Empty(person.Selection.Picked);
        Do("map-edit", new { pick = new[] { "0", "1" } });
        Do("map-edit", new { pick = new[] { "2" }, add = true });
        Assert.Equal([0, 1, 2], person.Selection.Vertices.ToArray());

        Do("map-edit", new { leave = true });
        Assert.Null(person.Selection.Editing);
        Assert.Single(person.Selection.Objects);
    }

    [Fact]
    public void AnAgentCanInsetExtrudeTurnAndScaleInEditMode()
    {
        var person = Screen();
        Do("map-edit", new { block = "crate", elements = "faces", pick = new[] { "up" } });
        var face = person.Selection.Faces.Single();
        Do("map-edit", new { inset = 0.25 });
        Assert.Contains("ann inset 1 face of crate", _host.Workspace.Map.Note!.Text);
        Do("map-edit", new { extrude = 1 });
        Assert.Contains("ann extruded 1 face of crate", _host.Workspace.Map.Note!.Text);
        Do("map-edit", new { scale = new[] { 0.5, 1, 0.5 } });
        Do("map-edit", new { rotate = 10, axis = "y" });
        Assert.Contains("ann turned 1 face of crate", _host.Workspace.Map.Note!.Text);
        Assert.Equal([face], person.Selection.Faces.ToArray());
        Assert.Equal(["inset_faces", "extrude_faces", "scale_elements", "rotate_elements"], person.History.Undo.Select(step => step.Label));

        Do("map-edit", new { block = "crate", elements = "faces", pick = new[] { "up" }, round = 0.05, steps = 1 });
        Assert.Contains("no corners", Fail("map-edit", new { elements = "corners", round = 0.1 }));
        Do("map-edit", new { elements = "faces" });
        Assert.Contains("2 changes at once", Fail("map-edit", new { extrude = 1, inset = 0.1 }));
        Assert.Contains("does not fit", Fail("map-edit", new { inset = 5 }));
        Assert.Contains("Only faces", Fail("map-edit", new { elements = "corners", extrude = 1 }));
        Assert.Equal(ElementKind.Faces, person.Selection.Editing);
        Assert.Equal(5, person.History.Undo.Count);
    }

    [Fact]
    public void AnAgentsMoveThatIsRefusedChangesNothing()
    {
        var person = Screen();
        Do("map-edit", new { block = "crate", elements = "faces" });
        var before = person.Selection;
        Assert.Contains("Nothing is picked", Fail("map-edit", new { by = new[] { 0, 1, 0 } }));
        Assert.Contains("no faces \"77\"", Fail("map-edit", new { pick = new[] { "77" } }));
        Assert.Contains("flat", Fail("map-edit", new { pick = new[] { "up" }, by = new[] { 0, -1, 0 } }));
        Assert.Same(before, person.Selection);
        Assert.Empty(person.History.Undo);

        // Nor in the middle of something the person does.
        _host.Editor.Begin(person, "move");
        Assert.Contains("in the middle", Fail("map-edit", new { leave = true }));
    }
}
