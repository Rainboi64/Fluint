//
// ScriptHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Runtime;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Storage;
using Xunit;

// Some tests use all cores.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Fluint.Scripts.Tests;

/// <summary>The scripts as the program sees them: found by scanning a folder of DLLs and reached through contracts only.</summary>
internal sealed class ScriptHost : IDisposable
{
    private static readonly Lazy<ModuleManifest> Manifest = new(() => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")));
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-scripts-").FullName;

    /// <summary>How many cores the next one uses for scripts on objects. 0 is all.</summary>
    public static int Cores;

    public ScriptHost(params Type[] boxes) : this(null, boxes)
    {
    }

    /// <param name="services">More than the modules, such as a main loop.</param>
    /// <param name="boxes">Boxes that only this test has.</param>
    public ScriptHost(Action<ModuleCollection>? services, params Type[] boxes)
    {
        Workspace = new LevelWorkspace(_folder);
        Modules = LoadedOnce.LoadManifest(Manifest.Value, configure: collection =>
        {
            collection.AddInstance<ILevelFileStore>(new LevelFileStore());
            collection.AddInstance(Workspace);
            collection.AddInstance<IConfigurationManager>(new PatientLimits(cores: Cores));
            foreach (var type in boxes.Append(typeof(TestBoxes)))
            {
                collection.AddModule(type);
            }

            services?.Invoke(collection);
        });
        Packet = Modules.GenerateModulePacket(null);
        Level = Packet.GetSingleton<ILevelDocuments>().Create();
        Workspace.Documents.Add(Level);
        Workspace.Current = Level;
        Session = Level.OpenSession("tester", LevelUserKind.Agent);
    }

    public LevelWorkspace Workspace { get; }

    public ModuleCollection Modules { get; }

    public ModulePacket Packet { get; }

    public LevelDocument Level { get; }

    public LevelSession Session { get; }

    public IScriptRunner Runner => Packet.GetSingleton<IScriptRunner>();

    public IRunPlayer Player => Packet.GetSingleton<IRunPlayer>();

    public IScriptFormat Format => Packet.GetSingleton<IScriptFormat>();

    public ILevelEditor Editor => Packet.GetSingleton<ILevelEditor>();

    public IVirtualFileSystem Project => Packet.GetSingleton<IVirtualFileSystem>();

    public static string Sample(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{name}.script"));
    }

    public void Dispose()
    {
        Packet.Dispose();
        Directory.Delete(_folder, true);
    }

    /// <summary>A script from its lines. The first one is left out when there is nothing to say.</summary>
    public ScriptDocument Read(string text)
    {
        return Format.Read("scripts/test.script", Encoding.UTF8.GetBytes(text.Contains("\"fluint_script\"", StringComparison.Ordinal) ? text : $"{{\"fluint_script\":1}}\n{text}"));
    }

    public void Write(string path, string text)
    {
        Project.Write(path, Encoding.UTF8.GetBytes(text));
    }

    public void Do(string json)
    {
        var result = Editor.ExecuteJson(Session, json);
        Assert.True(result.Ok, result.Error?.Message);
    }

    /// <summary>Starts paused, so that a test says itself how many moments there are.</summary>
    public RunStatus Start(string text, long seed = 1, int? cores = null, RunLimits? limits = null, bool keepOnError = false, string? settings = null)
    {
        var map = settings == null ? PropertyMap.Empty
            : System.Text.Json.JsonDocument.Parse(settings).RootElement.EnumerateObject().Aggregate(PropertyMap.Empty, (all, setting) => all.With(setting.Name, setting.Value.GetRawText()));
        return Runner.Start(Session, new RunStart
        {
            Path = "scripts/test.script", Seed = seed, Cores = cores, Speed = 0, Ticks = 0, Limits = limits, KeepOnError = keepOnError, Settings = map
        }, Read(text));
    }

    public RunStatus Step(int ticks = 1)
    {
        Player.Step(Level, ticks);
        return Wait();
    }

    public RunStatus Wait()
    {
        var status = Player.Wait(Level, Patient.Limit);
        Assert.True(status.HasEnded || status.State == RunState.Paused, $"It is still {status.State}.");
        return status;
    }

    /// <summary>What a variable has now, as JSON.</summary>
    public string Value(string variable)
    {
        return Assert.Single(Player.GetStatus(Level)!.Variables, one => one.Name == variable).Value;
    }

    /// <summary>What is wrong with a script, one line for each.</summary>
    public string Problems(string text)
    {
        return string.Join('\n', Runner.Check("scripts/test.script", Read(text)).Select(problem => $"{(problem.IsError ? "error" : "warning")} {problem.Box}: {problem.Message} {problem.Hint}"));
    }

    /// <summary>Runs a script once and gives its variables.</summary>
    public static Dictionary<string, string> Run(string text, params Type[] boxes)
    {
        using var host = new ScriptHost(boxes);
        Assert.DoesNotContain("error", host.Problems(text));
        host.Start(text);
        var status = host.Step();
        Assert.True(status.Problem == null, status.Problem?.ToString());
        return status.Variables.ToDictionary(variable => variable.Name, variable => variable.Value);
    }

    /// <summary>Everything in the level but the ids, as text. Ids are made anew for every object, also by a preview.</summary>
    public string State()
    {
        return string.Join('\n', Level.Objects().Select(entity => string.Join(' ', Level.Registry.GetComponents(entity).Where(record => record.TypeName != "fluint.member")
            .OrderBy(record => record.TypeName, StringComparer.Ordinal).Select(record => $"{record.TypeName} {LevelJson.Serialize(record.Value)}"))).Order(StringComparer.Ordinal));
    }
}

/// <summary>Boxes that only tests have.</summary>
public sealed class TestBoxes : IScriptBoxes
{
    [ScriptBox("test-fail", "Fails.")]
    public static double Fail(double a = 0)
    {
        throw new InvalidOperationException("It is broken.");
    }

    public static long Counted;

    [ScriptBox("test-count", "Counts how often it runs.", Acts = true)]
    public static void Count()
    {
        Interlocked.Increment(ref Counted);
    }

    [ScriptBox("test-nothing", "Gives null.")]
    public static (string Text, ScriptList<double> List) Nothing()
    {
        return (null!, null!);
    }

    [ScriptBox("test-hang", "Never comes back, but looks whether it should.", Acts = true)]
    public static void Hang(IScript script)
    {
        script.Stopping.WaitHandle.WaitOne();
        script.Stopping.ThrowIfCancellationRequested();
    }

    [ScriptBox("test-dice", "Chance.")]
    public static double Dice(ScriptDice dice)
    {
        return dice.Fraction();
    }

    [ScriptBox("test-wrong", "Its type is none of a script.")]
    public static decimal Wrong()
    {
        return 0;
    }
}
