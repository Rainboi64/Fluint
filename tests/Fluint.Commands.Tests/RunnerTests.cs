using System.Text.Json;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.SDK.Base;
using Fluint.SDK.Commands.Base;

namespace Fluint.Commands.Tests;

internal static class Packets
{
    /// <summary>
    ///     A container wired like the real one: registry, runner, gateway, the default policy, 'help', 'list'
    ///     and the given commands. No dispatcher, so commands run inline. Audit entries are kept in memory.
    /// </summary>
    public static ModulePacket Create(params Type[] commands)
    {
        return Create(new FakeConfiguration(), commands);
    }

    public static ModulePacket Create(FakeConfiguration configuration, params Type[] commands)
    {
        var modules = new ModuleCollection();
        modules.MapTransient(typeof(ICommandRunner), typeof(CommandRunner));
        modules.MapSingleton(typeof(ICommandRegistry), typeof(CommandRegistry));
        modules.MapSingleton(typeof(ICommandGateway), typeof(CommandGateway));
        modules.MapSingleton(typeof(ICommandAccessPolicy), typeof(CommandAccessPolicy));
        modules.AddInstance<ICommandAuditLog>(new RecordingAuditLog());
        modules.AddInstance<IConfigurationManager>(configuration);
        modules.MapTransient(typeof(ICommandConsole), typeof(CommandConsole));
        modules.AddInstance<Fluint.Layer.Diagnostics.ILogger>(SilentLogger.Create());
        modules.AddInstanced(typeof(HelpCommand));
        modules.AddInstanced(typeof(ListCommand));

        foreach (var command in commands)
        {
            modules.AddInstanced(command);
        }

        return modules.GenerateModulePacket(null);
    }

    public static List<CommandAuditEntry> Audit(ModulePacket packet)
    {
        return ((RecordingAuditLog)packet.Resolve<ICommandAuditLog>()).Entries;
    }

    public static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>What a result's data looks like once it is JSON, which is how an agent sees it.</summary>
    public static JsonElement AsJson(object data)
    {
        return JsonSerializer.SerializeToElement(data);
    }
}

public sealed class RecordingAuditLog : ICommandAuditLog
{
    public List<CommandAuditEntry> Entries
    {
        get;
    } = [];

    public void Record(CommandAuditEntry entry)
    {
        lock (Entries)
        {
            Entries.Add(entry);
        }
    }
}

/// <summary>A configuration manager that keeps everything in memory.</summary>
public sealed class FakeConfiguration : IConfigurationManager
{
    private readonly Dictionary<Type, IConfiguration> _values = [];

    public T Get<T>() where T : IConfiguration
    {
        if (!_values.TryGetValue(typeof(T), out var value))
        {
            value = (IConfiguration)Activator.CreateInstance(typeof(T))!;
            _values[typeof(T)] = value;
        }

        return (T)value;
    }

    public void Add(IConfiguration configuration)
    {
        _values[configuration.GetType()] = configuration;
    }

    public void Save()
    {
    }

    public bool Contains<T>() where T : IConfiguration
    {
        return _values.ContainsKey(typeof(T));
    }

    public FakeConfiguration AllowForAgents(params string[] commands)
    {
        Get<CommandGatewayConfiguration>().AllowedForAgents.AddRange(commands);
        return this;
    }
}

public class RunnerTests
{
    [Fact]
    public void Run_BindsWordsOrJson_AndHandsTheCommandTypedArguments()
    {
        var packet = Packets.Create(typeof(Sample));
        var runner = packet.CreateTransient<ICommandRunner>();
        var sample = packet.GetInstances<Sample>().Single();

        Assert.Equal(CommandStatus.Success, runner.Run("sample", ["crate", "3", "--shape", "sphere"]).Status);
        Assert.Equal(("crate", 3, Shape.Sphere), (sample.Last.Name, sample.Last.Count, sample.Last.Shape));

        Assert.Equal(CommandStatus.Success, runner.Run("SAMPLE", Packets.Json("""{"name":"box","count":4}""")).Status);
        Assert.Equal(("box", 4, Shape.Cube), (sample.Last.Name, sample.Last.Count, sample.Last.Shape));
    }

    [Fact]
    public void BadArguments_ComeBackAsAFailureWithTheUsage_AndTheCommandDoesNotRun()
    {
        var packet = Packets.Create(typeof(Sample));
        var runner = packet.CreateTransient<ICommandRunner>();

        var result = runner.Run("sample", ["crate", "many"]);

        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Equal(
            "parameter 'count': 'many' is not a whole number\n" +
            "usage: sample <name> <count> [scale] [visible] [shape] [output_file] [ids...]", result.Message);
        Assert.Null(packet.GetInstances<Sample>().Single().Last);
    }

    [Fact]
    public void UnknownCommand_IsAFailureThatPointsToList()
    {
        var result = Packets.Create().CreateTransient<ICommandRunner>().Run("nope", []);

        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Equal("Unknown command 'nope'. Type 'list' to see the commands.", result.Message);
    }

    [Fact]
    public void WronglyDeclaredCommand_IsLeftOut_AndTheOthersStillWork()
    {
        var packet = Packets.Create(typeof(RestNotLast), typeof(Ping));

        Assert.Null(packet.GetSingleton<ICommandRegistry>().Find("rest-first"));
        Assert.Equal("pong", packet.CreateTransient<ICommandRunner>().Run("ping", []).Message);
    }

    [Fact]
    public void Commands_AreListedSortedByName()
    {
        var registry = Packets.Create(typeof(Sample), typeof(Ping), typeof(Forward)).GetSingleton<ICommandRegistry>();

        Assert.Equal(["forward", "help", "list", "ping", "sample"], registry.Commands.Select(command => command.Name));
        Assert.Same(registry.Find("PING"), registry.Find("ping"));
    }

    // ---- commands that run other commands pass the answer on ----

    [Fact]
    public void Repeat_PassesOnWhatTheInnerCommandSaid_AndGivesItTheRestOfTheLineUntouched()
    {
        var runner = Packets.Create(typeof(Repeat), typeof(Echo)).CreateTransient<ICommandRunner>();

        var result = runner.Run("repeat", ["2", "echo", "--hi", "there"]);

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal("--hi there\n--hi there", result.Message);
    }

    [Fact]
    public void Repeat_FailsWhenTheInnerCommandFails()
    {
        var runner = Packets.Create(typeof(Repeat)).CreateTransient<ICommandRunner>();

        var result = runner.Run("repeat", ["2", "no-such-command"]);

        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Equal(2, Packets.AsJson(result.Data).GetProperty("failures").GetInt32());
    }

    [Fact]
    public void Write_SavesWhatTheConsoleWouldHaveShown()
    {
        var runner = Packets.Create(typeof(Write), typeof(Echo)).CreateTransient<ICommandRunner>();
        var path = Path.Combine(Path.GetTempPath(), $"fluint-write-{Guid.NewGuid():N}.txt");

        try
        {
            var result = runner.Run("write", [path, "echo", "kept", "in", "a", "file"]);

            Assert.Equal(CommandStatus.Success, result.Status);
            Assert.Equal("kept in a file", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- help and list are generated from the declarations ----

    [Fact]
    public void Help_IsGeneratedFromTheDeclaration()
    {
        var runner = Packets.Create(typeof(Sample)).CreateTransient<ICommandRunner>();

        var help = runner.Run("help", ["sample"]);

        Assert.Equal(CommandStatus.Success, help.Status);
        Assert.Contains("Has one parameter of every kind.", help.Message);
        Assert.Contains("usage:  sample <name> <count> [scale] [visible] [shape] [output_file] [ids...]", help.Message);
        Assert.Contains("access: write", help.Message);
        Assert.Contains("cube|sphere|rounded_cube", help.Message);

        var data = Packets.AsJson(help.Data);
        Assert.Equal("sample", data.GetProperty("name").GetString());
        Assert.Equal("write", data.GetProperty("access").GetString());

        var scale = data.GetProperty("parameters")[2];
        Assert.Equal("scale", scale.GetProperty("name").GetString());
        Assert.Equal("number", scale.GetProperty("type").GetString());
        Assert.False(scale.GetProperty("required").GetBoolean());
        Assert.Equal("1.5", scale.GetProperty("default").GetString());
    }

    [Fact]
    public void List_ReturnsEveryCommandAsData_AndATableForPeople()
    {
        var runner = Packets.Create(typeof(Sample), typeof(Forward)).CreateTransient<ICommandRunner>();

        var list = runner.Run("list", []);

        Assert.Contains("forward <command> [words...]", list.Message);
        Assert.Contains("dangerous", list.Message);

        var data = Packets.AsJson(list.Data);
        Assert.Equal(["forward", "help", "list", "sample"],
            data.EnumerateArray().Select(command => command.GetProperty("name").GetString()));
    }

    // ---- tab completion ----

    [Fact]
    public void Completion_OffersCommandNamesThatStartWithWhatWasTyped()
    {
        string[] names = ["mesh-color", "manifest", "list", "load"];

        Assert.Equal(["manifest", "mesh-color"], CommandCompletion.Complete("m", names));
        Assert.Equal(["list", "load"], CommandCompletion.Complete("L", names));
        Assert.Equal(["list", "load", "manifest", "mesh-color"], CommandCompletion.Complete("", names));
        Assert.Empty(CommandCompletion.Complete("x", names));

        // After a space the command name is finished; arguments are not completed.
        Assert.Empty(CommandCompletion.Complete("load ", names));
    }
}
