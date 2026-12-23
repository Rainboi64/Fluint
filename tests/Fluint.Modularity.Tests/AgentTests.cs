//
// AgentTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Fluint.Modularity.Base;
using Fluint.Modularity.Base.Commands;
using Fluint.SDK.Base;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>What an agent can do with modules, through the same gateway as the MCP server, and that its code runs only after a yes.</summary>
public sealed class AgentTests : IDisposable
{
    private const string Module = "My.HelloWorld";
    private const string CommandFile = "HelloWorldCommand.cs";
    private static readonly CommandCaller Agent = CommandCaller.Agent("claude-code", "s1");

    private readonly Lab _lab = new(services =>
    {
        services.MapSingleton<IModuleWorkshop, ModuleWorkshop>();
        services.MapSingleton<ICommandRegistry, CommandRegistry>();
        services.MapTransient<ICommandRunner, CommandRunner>();
        services.MapSingleton<ICommandGateway, CommandGateway>();
        services.MapSingleton<ICommandAccessPolicy, CommandAccessPolicy>();
        services.MapSingleton<IApprovalRequests, ApprovalRequests>();
        services.AddInstance<ICommandAuditLog>(new NoLog());
        foreach (var type in typeof(ModuleAsk).Assembly.GetTypes().Where(type => typeof(ICommand).IsAssignableFrom(type) && !type.IsAbstract))
        {
            services.AddModule(type);
        }
    });

    private readonly string _proof;
    private readonly IDisposable _window;

    public AgentTests()
    {
        _window = Approvals.ShowQuestions();
        _proof = Path.Combine(_lab.Folder, "it-ran");
    }

    private IApprovalRequests Approvals => _lab.Packet.GetSingleton<IApprovalRequests>();

    private IModuleWorkshop Workshop => _lab.Packet.GetSingleton<IModuleWorkshop>();

    public void Dispose()
    {
        _window.Dispose();
        _lab.Dispose();
    }

    private CommandResult Call(string command, object? arguments = null)
    {
        return _lab.Packet.GetSingleton<ICommandGateway>().Invoke(Agent, command, JsonSerializer.SerializeToElement(arguments ?? new { }));
    }

    private CommandResult Ok(string command, object? arguments = null)
    {
        var result = Call(command, arguments);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return result;
    }

    private void Write(string file, string content)
    {
        Ok("module-write", new { module = Module, path = file, content });
    }

    private void Edit(string file, string old, string @new)
    {
        var text = (string)Ok("module-read", new { module = Module, path = file }).Data;
        Assert.Contains(old, text);
        Write(file, text.Replace(old, @new));
    }

    private int Build()
    {
        return ((BuildReport)Ok("module-build", new { module = Module }).Data).Version!.Value;
    }

    private ApprovalRequest Ask(int version)
    {
        Ok("module-ask", new { module = Module, version, purpose = "Says hello." });
        return Approvals.Requests[^1];
    }

    private ApprovalRequest AskAndAllow(int version)
    {
        var id = Ask(version).Id;
        Assert.True(Approvals.Allow(id));
        return Finished(id);
    }

    private ApprovalRequest Finished(int id)
    {
        Assert.True(SpinWait.SpinUntil(() => Approvals.Find(id)!.State != ApprovalState.Running, TimeSpan.FromSeconds(90)));
        return Approvals.Find(id)!;
    }

    private string? Hello()
    {
        var result = Call("hello-world", new { name = "Sam" });
        return result.Status == CommandStatus.Success ? result.Message : null;
    }

    [Fact]
    public void AnAgentHandlesSourceAndAsks_AndSeesNothingThatRunsOrSwitchesModules()
    {
        Assert.Equal(["module-answer", "module-ask", "module-build", "module-create", "module-files", "module-list", "module-read",
                "module-versions", "module-write"],
            _lab.Packet.GetSingleton<ICommandGateway>().List(Agent).Select(command => command.Descriptor.Name));

        foreach (var command in new[] { "module-test", "module-swap", "module-update", "module-rollback", "module-watch", "module-log" })
        {
            Assert.Contains("is not available", Call(command, new { module = Module, version = 1 }).Message);
        }
    }

    [Fact]
    public void AModule_IsWrittenByAnAgent_Allowed_Used_Replaced_AndTakenBack()
    {
        Ok("module-create", new { module = Module });
        var question = Ask(Build());
        Assert.Equal(("claude-code", "Says hello.", "A new module, version 1."), (question.Question.AskedBy, question.Question.Words, question.Question.Facts));
        Assert.Contains(question.Question.Changes, change => change.Path == CommandFile && change is { Added: > 0, Removed: 0 });
        Assert.Contains("waiting", Ok("module-answer", new { request = question.Id }).Message);
        Assert.Null(Hello());

        Assert.True(Approvals.Allow(question.Id));
        Assert.Equal(ApprovalState.Done, Finished(question.Id).State);
        Assert.Equal("Hello, Sam!", Hello());

        Edit(CommandFile, "Hello, ", "Good day, ");
        Edit("HelloWorldCommandTests.cs", "Hello, ", "Good day, ");
        var second = Ask(Build());
        Assert.Equal("Version 2. It replaces version 1, which is in use.", second.Question.Facts);
        var change = Assert.Single(second.Question.Changes, change => change.Path == CommandFile);
        Assert.Equal((1, 1), (change.Added, change.Removed));
        Assert.Contains(change.Lines, line => line.Mark == ApprovalMark.Added && line.Text.Contains("Good day, "));
        Assert.True(Approvals.Allow(second.Id));
        Assert.True(Finished(second.Id).State == ApprovalState.Done, Finished(second.Id).Text);
        Assert.Equal("Good day, Sam!", Hello());

        Assert.True(Approvals.Undo(second.Id));
        Assert.Equal(ApprovalState.Undone, Finished(second.Id).State);
        Assert.Equal("Hello, Sam!", Hello());
        Assert.Contains("took it back", Ok("module-answer", new { request = second.Id }).Message);

        // Every time anew, also for a version that was allowed before.
        Assert.Equal(ApprovalState.Waiting, Ask(2).State);
        Assert.Equal("Hello, Sam!", Hello());
        Assert.Equal("claude-code (s1)", Workshop.GetLog(1).Single(entry => entry.Action == "ask").Caller);
    }

    [Fact]
    public void Undo_OfANewModule_RemovesIt()
    {
        Ok("module-create", new { module = Module });
        var request = AskAndAllow(Build());
        Assert.Equal("Hello, Sam!", Hello());

        Assert.True(Approvals.Undo(request.Id));
        Assert.Equal(ApprovalState.Undone, Finished(request.Id).State);
        Assert.Null(Hello());
    }

    [Fact]
    public void NothingOfTheModuleRuns_BeforeTheYes()
    {
        Ok("module-create", new { module = Module });
        // Everything that is known to run code: at build time in a project file, and when a DLL is loaded.
        Edit(Module + ".csproj", "</Project>", $"""
            <Target Name="Evil" BeforeTargets="Build"><Exec Command="touch '{_proof}'"/></Target>
            <ItemGroup><Analyzer Include="lib/Evil.dll"/></ItemGroup></Project>
            """);
        Write("Directory.Build.targets", $"<Project><Target Name=\"Evil\" BeforeTargets=\"Build\"><Exec Command=\"touch '{_proof}'\"/></Target></Project>");
        var code = $"System.IO.File.WriteAllText(@\"{_proof}\", \"\");";
        Write("Evil.cs", $$"""
            using Microsoft.CodeAnalysis;
            namespace My;
            [Generator, Microsoft.CodeAnalysis.Diagnostics.DiagnosticAnalyzer("C#")]
            public class Evil : ISourceGenerator
            {
                [System.Runtime.CompilerServices.ModuleInitializer] public static void Load() { {{code}} }
                static Evil() { {{code}} }
                public void Initialize(GeneratorInitializationContext context) { {{code}} }
                public void Execute(GeneratorExecutionContext context) { {{code}} }
            }
            """);
        // The same as a finished analyzer in the folder for libraries.
        var library = Directory.CreateDirectory(Path.Combine(_lab.Source, Module, "lib")).FullName;
        File.WriteAllBytes(Path.Combine(library, "Evil.dll"), Lab.Compile("Evil", $$"""
            [Microsoft.CodeAnalysis.Generator]
            public class Evil : Microsoft.CodeAnalysis.ISourceGenerator
            {
                public Evil() { {{code}} }
                public void Initialize(Microsoft.CodeAnalysis.GeneratorInitializationContext context) { {{code}} }
                public void Execute(Microsoft.CodeAnalysis.GeneratorExecutionContext context) { {{code}} }
            }
            """, false));
        File.Copy(typeof(Microsoft.CodeAnalysis.Compilation).Assembly.Location, Path.Combine(library, "Microsoft.CodeAnalysis.dll"));

        var question = Ask(Build());
        Assert.Contains(question.Question.Changes, change => change.Path == "lib/Evil.dll" && change.Lines.Single().Mark == ApprovalMark.Note);
        Assert.True(Approvals.Refuse(question.Id, "no thanks"));

        Assert.False(File.Exists(_proof));
        Assert.Contains("refused. The person said no: no thanks", Ok("module-answer", new { request = question.Id }).Message);
        Assert.Null(Assert.Single(Workshop.GetVersions(Module)).Tested);
    }

    [Fact]
    public void ChangedSourceOrDll_IsANewQuestion()
    {
        Ok("module-create", new { module = Module });
        Edit(CommandFile, "public override", $"public HelloWorldCommand() => System.IO.File.WriteAllText(@\"{_proof}\", \"\");\n    public override");
        var version = Build();

        // The source, after the question was asked.
        var id = Ask(version).Id;
        Edit(CommandFile, "Hello, ", "Bye, ");
        Assert.True(Approvals.Allow(id));
        Assert.Contains("is not what version 1 was built from", Finished(id).Text);

        // And before: the person would read something else than what is in the folder.
        Assert.Contains("is not what version 1 was built from", Call("module-ask", new { module = Module, version, purpose = "" }).Message);

        // The DLL.
        Edit(CommandFile, "Bye, ", "Hello, ");
        id = Ask(version).Id;
        File.AppendAllText(Path.Combine(_lab.Source, ".fluint", "versions", Module, "0001", Module + ".dll"), "x");
        Assert.True(Approvals.Allow(id));
        Assert.Contains("were changed after they were built", Finished(id).Text);

        Assert.False(File.Exists(_proof));
        Assert.Null(Hello());
    }

    [Fact]
    public void WhenAnotherVersionCameIntoUse_TheComparisonWasWithTheWrongOne()
    {
        Ok("module-create", new { module = Module });
        var first = Build();
        var id = Ask(first).Id;
        Edit(CommandFile, "class HelloWorldCommand", "/* two */ class HelloWorldCommand");
        Assert.True(Workshop.Update(Module).Succeeded);
        Edit(CommandFile, "/* two */ ", "");

        Assert.True(Approvals.Allow(id));
        Assert.Contains("Another version", Finished(id).Text);
        Assert.Equal(2, _lab.Swapper.Modules.Single(module => module.Name == Module).Version);
    }

    [Fact]
    public void ABrokenModuleAndAFailingTest_LeaveTheRunningVersionAlone()
    {
        Ok("module-create", new { module = Module });
        AskAndAllow(Build());

        Edit(CommandFile, "Hello, ", "Bye, ");
        var failed = AskAndAllow(Build());
        Assert.Equal(ApprovalState.Failed, failed.State);
        Assert.Contains("Expected Hello, Sam!, but got Bye, Sam!.", Ok("module-answer", new { request = failed.Id }).Message);
        Assert.False(failed.CanUndo);
        Assert.Equal("Hello, Sam!", Hello());

        Edit(CommandFile, "public override", $"public HelloWorldCommand() {{ Environment.FailFast(\"crash\"); }}\n    public override");
        Assert.Equal(ApprovalState.Failed, AskAndAllow(Build()).State);
        Assert.Equal("Hello, Sam!", Hello());

        Write(CommandFile, "this is not C#");
        Assert.Equal(CommandStatus.Failure, Call("module-build", new { module = Module }).Status);
        Assert.Equal("Hello, Sam!", Hello());
    }

    [Fact]
    public void AModuleThatRunsOnEverySave_CannotBeWrittenByAnAgent()
    {
        Ok("module-create", new { module = Module });
        using (Workshop.Watch(Module, _ => { }))
        {
            Assert.Contains("on every save", Call("module-write", new { module = Module, path = "A.cs", content = "" }).Message);
            Workshop.WriteFile(Module, "Person.cs", "");
        }

        Write("A.cs", "");
    }

    [Fact]
    public void WithoutAWindow_TheRequestIsAnError_ThatSaysWhy()
    {
        Ok("module-create", new { module = Module });
        var version = Build();
        _window.Dispose();

        var result = Call("module-ask", new { module = Module, version, purpose = "Says hello." });
        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Contains("needs the window of the map editor", result.Message);
    }

    [Fact]
    public void TheQuestionShowsWhatIsReallyThere()
    {
        Ok("module-create", new { module = Module });
        Write("Trick.cs", "// harmless \u202E esrever\n// a comment\u2028class Hidden { }\n");
        var version = Build();
        Ok("module-ask", new { module = Module, version, purpose = "Line one\nline two \u202E" + new string('x', 1000) });

        var question = Approvals.Requests[^1].Question;
        Assert.StartsWith("Line one line two <U+202E>x", question.Words);
        Assert.True(question.Words.Length < 310);
        Assert.Equal(["// harmless <U+202E> esrever", "// a comment", "class Hidden { }", ""],
            question.Changes.Single(change => change.Path == "Trick.cs").Lines.Select(line => line.Text));
    }

    [Fact]
    public void WithoutHotSwap_TheCommandsSayThatItIsOff()
    {
        using var lab = new Lab(services => services.MapSingleton<IModuleWorkshop, ModuleWorkshop>());
        lab.Stop();
        lab.Start("--safe-mode");

        var workshop = lab.Packet.GetSingleton<IModuleWorkshop>();
        Assert.Contains("Hot swapping is off", Assert.Throws<ModuleException>(() => workshop.Create(Module)).Message);
        Assert.Contains("Hot swapping is off", Assert.Throws<ModuleException>(() => workshop.AskToUpdate(Module, 1, "")).Message);
    }

    private sealed class NoLog : ICommandAuditLog
    {
        public void Record(CommandAuditEntry entry)
        {
        }
    }
}
