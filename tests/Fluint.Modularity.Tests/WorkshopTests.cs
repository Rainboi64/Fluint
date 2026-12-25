//
// WorkshopTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Fluint.Modularity.Base;
using Fluint.SDK.Base;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>From source to running code, with real trial processes.</summary>
public sealed class WorkshopTests : IDisposable
{
    private const string Module = "My.HelloWorld";
    private const string CommandFile = "HelloWorldCommand.cs";
    private readonly Lab _lab = new(services =>
    {
        services.MapSingleton<IModuleWorkshop, ModuleWorkshop>();
        services.MapSingleton<ICommandRegistry, CommandRegistry>();
    });

    private ICommandRegistry Registry => _lab.Packet.GetSingleton<ICommandRegistry>();

    private ModuleWorkshop Workshop => (ModuleWorkshop)_lab.Packet.GetSingleton<IModuleWorkshop>();

    public void Dispose()
    {
        _lab.Dispose();
    }

    private void Edit(string file, string old, string @new)
    {
        var text = Workshop.ReadFile(Module, file);
        Assert.Contains(old, text);
        Workshop.WriteFile(Module, file, text.Replace(old, @new));
    }

    [Fact]
    public void ANewModule_IsCreated_Built_Tested_Swapped_Changed_AndRolledBack()
    {
        var runner = new CommandRunner(Registry);
        Assert.Null(Registry.Find("hello-world"));

        Workshop.Create(Module);
        var first = Workshop.Update(Module);
        Assert.True(first.Succeeded, first.ToString());
        Assert.Empty(first.Build.Diagnostics);
        Assert.Equal("HelloWorldCommandTests.GreetsByName", Assert.Single(first.Trial!.Tests).Name);
        Assert.Equal("Hello, Sam!", runner.Run("hello-world", ["Sam"]).Message);

        Edit(CommandFile, "Hello, ", "Good morning, ");
        var failed = Workshop.Update(Module);
        Assert.False(failed.Succeeded);
        Assert.Null(failed.Swap);
        Assert.Equal("Expected Hello, Sam!, but got Good morning, Sam!.", failed.Trial!.Tests.Single().Error);
        Assert.Equal("Hello, Sam!", runner.Run("hello-world", ["Sam"]).Message);
        Assert.Contains("has not passed its test",
            Assert.Throws<ModuleException>(() => Workshop.Swap(Module, failed.Build.Version!.Value)).Message);

        Edit("HelloWorldCommandTests.cs", "Hello, ", "Good morning, ");
        var second = Workshop.Update(Module);
        Assert.True(second.Succeeded, second.ToString());
        Assert.True(second.Swap!.Unload!.Collected, second.ToString());
        Assert.Equal("Good morning, Sam!", runner.Run("hello-world", ["Sam"]).Message);

        var back = Workshop.RollBack(Module);
        Assert.Equal((3, 1), (back.FromVersion, back.ToVersion)); // 2 failed its test, so it is skipped
        Assert.Equal("Hello, Sam!", runner.Run("hello-world", ["Sam"]).Message);

        Assert.Null(Workshop.RollBack(Module).ToVersion);
        Assert.Null(Registry.Find("hello-world"));
        Assert.Equal([true, false, true], Workshop.GetVersions(Module).Select(version => version.Tested));
    }

    [Fact]
    public void BuildErrors_HaveFileLineAndCode()
    {
        Workshop.Create(Module);
        Workshop.WriteFile(Module, "sub/Broken.cs", "namespace X;\n\npublic class Y { int z = nothing; }\n");

        var report = Workshop.Build(Module);

        Assert.False(report.Succeeded);
        var error = Assert.Single(report.Diagnostics, diagnostic => diagnostic.IsError);
        Assert.Equal(("sub/Broken.cs", 3, 26, "CS0103"), (error.File, error.Line, error.Column, error.Code));
        Assert.StartsWith("sub/Broken.cs(3,26): error CS0103: ", error.ToString());
        Assert.Empty(Workshop.GetVersions(Module));
    }

    [Theory]
    [InlineData("<PackageReference Include=\"Serilog\" Version=\"4.0.0\"/>", "FLUINT1001")]
    [InlineData("<ProjectReference Include=\"..\\Other\\Other.csproj\"/>", "FLUINT1002")]
    public void WhatTheBuildDoesNotSupport_IsAnError_NotIgnored(string item, string code)
    {
        Workshop.Create(Module);
        Edit(Module + ".csproj", "</ItemGroup>", item + "</ItemGroup>");

        var error = Assert.Single(Workshop.Build(Module).Diagnostics);

        Assert.Equal((code, Module + ".csproj"), (error.Code, error.File));
        Assert.True(error.Line > 0);
    }

    [Fact]
    public void APackageThatFluintShips_IsUsed_WithoutADownload()
    {
        const string library = "Newtonsoft.Json";
        var modules = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "base"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, library + ".dll"),
            Path.Combine(modules.FullName, library + ".dll"), true);

        Workshop.Create(Module);
        Edit(Module + ".csproj", "</ItemGroup>", $"<PackageReference Include=\"{library}\" Version=\"13.0.3\"/></ItemGroup>");
        Workshop.WriteFile(Module, "Uses.cs",
            "namespace X;\n\npublic class Uses { public string Text => Newtonsoft.Json.JsonConvert.SerializeObject(1); }\n");

        var report = Workshop.Build(Module);

        Assert.True(report.Succeeded, report.ToString());
        Assert.Empty(report.Diagnostics);
    }

    [Fact]
    public void UnchangedSource_GivesTheSameVersion()
    {
        Workshop.Create(Module);

        Assert.Equal(1, Workshop.Build(Module).Version);
        Assert.Equal(1, Workshop.Build(Module).Version);
    }

    [Theory]
    [InlineData("Environment.FailFast(\"crash\");", "before it was done")]
    [InlineData("Thread.Sleep(-1);", "did not finish within")]
    [InlineData("throw new InvalidOperationException(\"broken\");", "broken")]
    public void AModuleThatCrashesOrHangs_OnlyTakesTheTrialProcessWithIt(string code, string problem)
    {
        Workshop.TrialTimeout = code.Contains("Sleep", StringComparison.Ordinal) ? TimeSpan.FromSeconds(5) : Patient.Limit;
        Workshop.Create(Module);
        Edit(CommandFile, "public override", $"public HelloWorldCommand() {{ {code} }}\n    public override");

        var report = Workshop.Update(Module);

        Assert.False(report.Succeeded);
        Assert.Null(report.Swap);
        Assert.Contains(problem, report.Trial!.ToString());
    }

    [Fact]
    public void DataOfACommand_DoesNotKeepItsModuleInMemory()
    {
        var runner = new CommandRunner(Registry);
        Workshop.Create(Module);
        Edit(CommandFile, "CommandResult.Text($\"Hello, {arguments.Name}!\")",
            "CommandResult.Ok(new { greeting = new[] { arguments.Name }, ages = new System.Collections.Generic.Dictionary<string, int> { [arguments.Name] = 7 } }, \"Hello, Sam!\")");
        Assert.True(Workshop.Update(Module).Succeeded);

        var json = Newtonsoft.Json.JsonConvert.SerializeObject(runner.Run("hello-world", ["Sam"]).Data);

        Assert.Equal("{\"greeting\":[\"Sam\"],\"ages\":{\"Sam\":7}}", json);
        Assert.True(Workshop.RollBack(Module).Unload!.Collected);
    }

    [Fact]
    public void ASwap_TellsWhoeverListsCommands_AlsoWhenOnlyAParameterChanged()
    {
        Registry.Refresh();
        var changes = 0;
        Registry.Changed += () => changes++;
        Workshop.Create(Module);

        Assert.True(Workshop.Update(Module).Succeeded);
        Assert.Equal(1, changes);

        Edit(CommandFile, "public override", "/* the same command */ public override");
        Assert.True(Workshop.Update(Module).Succeeded);
        Assert.Equal(1, changes);

        Edit(CommandFile, "[Parameter(\"", "[Parameter(\"Changed: ");
        Assert.True(Workshop.Update(Module).Succeeded);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void TheLog_SaysWhoAskedForIt()
    {
        var agent = CommandCaller.Agent("claude-code", "s1");
        Workshop.Create(Module);

        using (CommandContext.Enter(new CommandContext(agent, (_, _) => null, (_, _) => null)))
        {
            Assert.True(Workshop.Update(Module).Succeeded);
        }

        Assert.Equal([("swap", "claude-code (s1)"), ("test", "claude-code (s1)"), ("build", "claude-code (s1)"), ("create", null)],
            Workshop.GetLog(4).Select(entry => (entry.Action, entry.Caller)));
    }

    [Fact]
    public void Watch_UpdatesAfterASave()
    {
        Workshop.Create(Module);
        Assert.True(Workshop.Update(Module).Succeeded);
        var runner = new CommandRunner(Registry);
        using var reports = new BlockingCollection<UpdateReport>();

        using (Workshop.Watch(Module, reports.Add))
        {
            Edit("HelloWorldCommandTests.cs", "Hello, ", "Hey, ");
            Edit(CommandFile, "Hello, ", "Hey, ");
            Assert.True(reports.TryTake(out var report, Patient.Limit));
            Assert.True(report.Succeeded, report.ToString());
        }

        Assert.Equal("Hey, Sam!", runner.Run("hello-world", ["Sam"]).Message);
    }

    [Theory]
    [InlineData("My.class")]
    [InlineData("../up")]
    [InlineData("a b")]
    public void BadModuleNames_AreRefused(string name)
    {
        Assert.Throws<ModuleException>(() => Workshop.Create(name));
        Assert.DoesNotContain(Directory.GetDirectories(_lab.Source), path => !path.EndsWith(".fluint"));
    }
}
