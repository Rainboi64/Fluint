//
// SwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Fluint.Modularity.Tests;

public class SwapTests
{
    /// <summary>A greeter that says <paramref name="word" />. <paramref name="extra" /> goes into the class.</summary>
    internal static string Greeter(string word, string extra = "", string interfaces = "")
    {
        return $$"""
                 public class Greeter : IGreeter{{interfaces}}
                 {
                     public int Calls { get; set; }
                     public event EventHandler<string> Greeted;
                     public string Greet(string name) { Calls++; Greeted?.Invoke(this, name); return "{{word}} " + name; }
                     public T Echo<T>(T value) => value;
                     public bool TryParse(string text, out int value) => int.TryParse(text, out value);
                     {{extra}}
                 }
                 """;
    }

    private static string Part(string name)
    {
        return $$"""public class Part : IPart { public string Name => "{{name}}"; }""";
    }

    private static string Tool(string name)
    {
        return $$"""public class Tool : ITool { public string Name => "{{name}}"; }""";
    }

    [Fact]
    public void Singleton_AReferenceTakenBeforeTheSwap_ReachesTheNewVersion()
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello"));
        var greeter = lab.Packet.GetSingleton<IGreeter>();
        Assert.Equal("Hello Sam", greeter.Greet("Sam"));

        var report = lab.Swap(Greeter("Hi"));

        Assert.Equal("Hi Sam", greeter.Greet("Sam"));
        Assert.Same(greeter, lab.Packet.GetSingleton<IGreeter>());
        Assert.Equal((1, 2), (report.FromVersion, report.ToVersion));
        Assert.True(report.Unload!.Collected);
    }

    [Fact]
    public void Singleton_TheForwardingObject_HandlesGenericsAndOutParameters()
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello"));
        var greeter = lab.Packet.GetSingleton<IGreeter>();

        Assert.Equal(7, greeter.Echo(7));
        Assert.Equal("text", greeter.Echo("text"));
        Assert.True(greeter.TryParse("42", out var number));
        Assert.Equal(42, number);
        greeter.Calls = 5;
        Assert.Equal(5, greeter.Calls);
    }

    [Fact]
    public void Singleton_AnExceptionOfTheModule_ArrivesUnchanged()
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello").Replace("Calls++;", "throw new InvalidOperationException(\"no\");"));

        Assert.Equal("no", MessageOf(lab.Packet.GetSingleton<IGreeter>()));

        lab.Swap(Greeter("Hi")); // The failed call was counted as finished, or this would time out.
    }

    // An exception remembers the methods it passed through, so keeping one keeps the module in memory.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string MessageOf(IGreeter greeter)
    {
        return Assert.Throws<InvalidOperationException>(() => greeter.Greet("x")).Message;
    }

    [Fact]
    public void Singleton_EventSubscriptions_MoveToTheNewVersion()
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello"));
        var greeter = lab.Packet.GetSingleton<IGreeter>();
        var heard = new List<string>();
        EventHandler<string> handler = (_, name) => heard.Add(name);
        greeter.Greeted += handler;

        lab.Swap(Greeter("Hi"));
        greeter.Greet("Sam");
        greeter.Greeted -= handler;
        greeter.Greet("Kim");

        Assert.Equal(["Sam"], heard);
    }

    [Fact]
    public void AHandlerOfTheOldVersion_IsRemoved_AndDoesNotKeepItInMemory()
    {
        // The tool subscribes to a singleton of another module and never unsubscribes.
        const string tool = """
                            public class Tool : ITool
                            {
                                public string Name => "listener";
                                public Tool(IGreeter greeter) { greeter.Greeted += (_, name) => Journal.Add("VERSION " + name); }
                            }
                            """;
        using var lab = new Lab();
        lab.Swap(Greeter("Hello"), "Test.Greeter");
        lab.Swap(tool.Replace("VERSION", "old"));
        lab.Packet.GetInstances();

        lab.Swap(tool.Replace("VERSION", "new")); // Swap checks that the old version was collected.
        lab.Packet.GetInstances();
        Journal.Take();
        lab.Packet.GetSingleton<IGreeter>().Greet("Sam");

        Assert.Equal(["new Sam"], Journal.Take());
    }

    [Fact]
    public void Singleton_AConsumerInAnotherModule_FollowsTheSwap()
    {
        using var lab = new Lab(services => services.MapSingleton<IReception, Reception>());
        lab.Swap(Greeter("Hello"));
        var reception = lab.Packet.GetSingleton<IReception>();

        lab.Swap(Greeter("Hi"));

        Assert.Equal("Hi Sam", reception.Greeter.Greet("Sam"));
    }

    [Fact]
    public void Transient_NewRequestsGetTheNewClass_AndOwnRecreatesTheLiveOne()
    {
        using var lab = new Lab();
        lab.Swap(Part("one"));
        using var owned = lab.Packet.Own<IPart>();
        Assert.Equal("one", owned.Value.Name);

        lab.Swap(Part("two"));

        Assert.Equal("two", lab.Packet.CreateTransient<IPart>().Name);
        Assert.Equal("two", owned.Value.Name);
    }

    [Fact]
    public void Transient_AnOldObjectSomebodyKept_IsReportedAsALeak_UntilItIsReleased()
    {
        using var lab = new Lab();
        lab.Swap(Part("one"));
        var kept = Keep(lab);

        var report = lab.Swapper.Swap(Lab.Module, lab.Add(Part("two")));

        Assert.True(report.Succeeded);
        Assert.False(report.Unload!.Collected);
        Assert.Contains(report.Unload.LikelyHolders, holder => holder.Contains("Part"));
        Assert.Contains("OLD VERSION STILL IN MEMORY", report.ToString());
        Assert.Contains(lab.Database.ModuleHistory.GetLog(5), entry => entry.Action == "leak");

        kept[0] = null;
        Assert.True(Assert.Single(lab.Swapper.CheckUnloads()).Collected);
        Assert.Empty(lab.Swapper.CheckUnloads());
    }

    // In a method of its own, so that no hidden local variable of the test holds the object.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object?[] Keep(Lab lab)
    {
        return [lab.Packet.CreateTransient<IPart>()];
    }

    [Fact]
    public void Instanced_TheListChanges_UnchangedModulesKeepTheirObject_AndConsumersAreTold()
    {
        using var lab = new Lab();
        lab.Swap(Tool("other"), "Test.Other");
        lab.Swap(Tool("one"));
        var other = Other(lab);
        var names = lab.Packet.ViewInstances(modules => modules.OfType<ITool>().Select(tool => tool.Name).Order().ToArray());
        Assert.Equal(["one", "other"], names.Value);
        var changes = new List<ModulesChangedEventArgs>();
        lab.Packet.ModulesChanged += (_, change) => changes.Add(change);
        var version = lab.Packet.Version;

        lab.Swap(Tool("two"));

        Assert.Equal(["other", "two"], names.Value);
        Assert.Same(other, Other(lab));
        Assert.Equal(version + 1, lab.Packet.Version);
        Assert.Equal((Lab.Module, true), (Assert.Single(changes).Module, changes[0].InstancedChanged));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ITool Other(Lab lab)
    {
        return lab.Packet.GetInstances().OfType<ITool>().Single(tool => tool.Name == "other");
    }

    [Fact]
    public void AModuleCanBeAddedAndRemovedWhileRunning()
    {
        using var lab = new Lab();
        lab.Packet.GetInstances();

        lab.Swap(Tool("one"));
        Assert.Contains(lab.Packet.GetInstances(), module => module is ITool);

        var removed = lab.Swapper.Swap(Lab.Module, 0);
        Assert.True(removed.Succeeded, removed.ToString());
        Assert.Null(removed.ToVersion);
        Assert.DoesNotContain(lab.Packet.GetInstances(), module => module is ITool);
    }

    [Fact]
    public void RemovedSingleton_SaysSoWhenCalled_AndWorksAgainWhenTheModuleReturns()
    {
        using var lab = new Lab();
        var version = lab.Swap(Greeter("Hello")).ToVersion!.Value;
        var greeter = lab.Packet.GetSingleton<IGreeter>();

        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        var exception = Assert.Throws<ModuleException>(() => greeter.Greet("Sam"));
        Assert.Contains("IGreeter", exception.Message);

        Assert.True(lab.Swapper.Swap(Lab.Module, version).Succeeded);
        Assert.Equal("Hello Sam", greeter.Greet("Sam"));
    }

    [Fact]
    public void State_IsHandedOver_WithItsVersionNumber()
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello", """
                                  public int StateVersion => 1;
                                  public string CaptureState() => Calls.ToString();
                                  public void RestoreState(int version, string state) => Calls = int.Parse(state);
                                  """, ", IHandoverState"));
        var greeter = lab.Packet.GetSingleton<IGreeter>();
        greeter.Greet("a");
        greeter.Greet("b");

        // Version 2 stores its state differently and still understands the old form.
        lab.Swap(Greeter("Hi", """
                               public int StateVersion => 2;
                               public string CaptureState() => "calls=" + Calls;
                               public void RestoreState(int version, string state)
                                   => Calls = int.Parse(version == 1 ? state : state.Substring(6));
                               """, ", IHandoverState"));

        Assert.Equal(2, greeter.Calls);
    }

    [Theory]
    [InlineData("public Greeter() { Journal.Add(\"built\"); throw new Exception(\"constructor failed\"); }", "",
        "constructor failed")]
    [InlineData("""
                public int StateVersion => 1; public string CaptureState() => "";
                public void RestoreState(int version, string state) => throw new Exception("restore failed");
                """, ", IHandoverState", "restore failed")]
    public void AFailureBeforeTheSwitch_KeepsTheOldVersionRunning(string extra, string interfaces, string message)
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello", """
                                  public int StateVersion => 1; public string CaptureState() => "";
                                  public void RestoreState(int version, string state) { }
                                  """, ", IHandoverState"));
        var greeter = lab.Packet.GetSingleton<IGreeter>();
        greeter.Greet("a");
        var version = lab.Packet.Version;

        var report = lab.Swapper.Swap(Lab.Module, lab.Add(Greeter("Hi", extra, interfaces)));

        Assert.False(report.Succeeded);
        Assert.Contains(message, report.Error);
        Assert.Equal("Hello Sam", greeter.Greet("Sam"));
        Assert.Equal(2, greeter.Calls); // Still the same object, not a rebuilt one.
        Assert.Equal(version, lab.Packet.Version);
        Assert.All(lab.Swapper.CheckUnloads(), unload => Assert.True(unload.Collected));

        lab.Swap(Greeter("Hey"));
        Assert.Equal("Hey Sam", greeter.Greet("Sam"));
    }

    [Fact]
    public void AModuleBuiltAgainstAnotherContract_IsRefused_WithTheMissingMember()
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello"));
        var greeter = lab.Packet.GetSingleton<IGreeter>();

        // The same assembly name, but with a method the running one does not have.
        var newer = CSharpCompilation.Create("Fluint.Modularity.Tests",
            [
                CSharpSyntaxTree.ParseText("""
                                           namespace Fluint.Modularity.Tests;
                                           public static class Journal
                                           {
                                               public static void Add(string line) { }
                                               public static void AddedInTheFuture() { }
                                           }
                                           public interface ITool : Fluint.Layer.IModule { string Name { get; } }
                                           """)
            ],
            Lab.AllReferences.Where(reference => !reference.Display!.EndsWith("Fluint.Modularity.Tests.dll")),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var bytes = Lab.Compile(Lab.Module, """
                                            public class Tool : ITool
                                            {
                                                public string Name { get { Journal.AddedInTheFuture(); return ""; } }
                                            }
                                            """,
            references:
            [
                .. Lab.AllReferences.Where(reference => !reference.Display!.EndsWith("Fluint.Modularity.Tests.dll")),
                newer.ToMetadataReference()
            ]);
        var version = lab.Store.AddVersion(Lab.Module, new Dictionary<string, byte[]> { ["Test.Module.dll"] = bytes });

        var report = lab.Swapper.Swap(Lab.Module, version);

        Assert.False(report.Succeeded);
        Assert.Contains("built against a different Fluint.Layer", report.Error);
        Assert.Contains("AddedInTheFuture", report.Error);
        Assert.Equal("Hello Sam", greeter.Greet("Sam"));
    }

    [Fact]
    public void AModuleThatDoesNotSayItIsLive_IsRefused()
    {
        using var lab = new Lab();

        var report = lab.Swapper.Swap(Lab.Module, lab.Add(Tool("one"), declareLive: false));

        Assert.False(report.Succeeded);
        Assert.Contains("declares no swap level", report.Error);
    }

    [Theory]
    [InlineData("Fluint.Layer")]
    [InlineData("Fluint.Storage")]
    public void ThePartsOfTheProcessItself_NeedARestart(string module)
    {
        using var lab = new Lab();

        var report = lab.Swapper.Swap(module, 0);

        Assert.False(report.Succeeded);
        Assert.Contains("restart Fluint", report.Error);
        Assert.Equal(SwapLevel.RestartRequired, lab.Swapper.Modules.Single(info => info.Name == module).Level);
    }

    [Fact]
    public void ChangedFiles_AreNotLoaded()
    {
        using var lab = new Lab();
        var version = lab.Add(Tool("one"));
        var path = Directory.GetFiles(lab.Source, "Test.Module.dll", SearchOption.AllDirectories).Single();
        File.WriteAllBytes(path, Lab.Compile(Lab.Module, Tool("evil")));

        var report = lab.Swapper.Swap(Lab.Module, version);

        Assert.False(report.Succeeded);
        Assert.Contains("were changed after they were built", report.Error);
    }

    [Fact]
    public async Task CallsFromOtherThreads_DuringSwaps_NeverFailAndNeverSeeAMix()
    {
        using var lab = new Lab();
        // Both halves of one call must come from the same version.
        static string Source(string word) => Greeter(word).Replace("return \"" + word + " \" + name;",
            $"var first = \"{word}\"; Thread.Yield(); return first + \"{word}\";");
        lab.Swap(Source("a"));
        var greeter = lab.Packet.GetSingleton<IGreeter>();
        using var stop = new CancellationTokenSource();
        var calls = 0;

        var callers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                var answer = greeter.Greet("x");
                Assert.True(answer is "aa" or "bb", answer);
                Interlocked.Increment(ref calls);
            }
        })).ToArray();

        for (var i = 0; i < 10; i++)
        {
            lab.Swap(Source(i % 2 == 0 ? "b" : "a"));
        }

        await stop.CancelAsync();
        await Task.WhenAll(callers);
        Assert.True(calls > 100, calls.ToString());
    }

    [Fact]
    public async Task ACallThatDoesNotEnd_CancelsTheSwap()
    {
        using var lab = new Lab();
        lab.Swap(Greeter("Hello").Replace("Calls++;", "Calls++; if (name == \"wait\") Gate.Wait();")
                 + "public static class Gate { public static void Wait() { while (Journal.Take() is not [\"go\"]) Thread.Sleep(5); } }");
        var greeter = lab.Packet.GetSingleton<IGreeter>();
        var running = Task.Run(() => greeter.Greet("wait"));
        SpinWait.SpinUntil(() => greeter.Calls == 1);

        var report = lab.Swapper.Swap(Lab.Module, lab.Add(Greeter("Hi")));

        Assert.False(report.Succeeded);
        Assert.Contains("has been running for more than", report.Error);
        Journal.Add("go");
        Assert.Equal("Hello wait", await running);
        lab.Swap(Greeter("Hi"));
    }

    [Fact]
    public void AHundredSwaps_DoNotGrowMemory()
    {
        using var lab = new Lab();
        const string module = "Test.Hundred";
        int[] versions =
        [
            lab.Add(Greeter("a") + Part("a") + Tool("a"), module), lab.Add(Greeter("b") + Part("b") + Tool("b"), module)
        ];
        lab.Swapper.Swap(module, versions[1]);
        var greeter = lab.Packet.GetSingleton<IGreeter>();

        long Run(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var report = lab.Swapper.Swap(module, versions[i % 2]);
                Assert.True(report is { Succeeded: true, Unload.Collected: true }, report.ToString());
                Assert.Equal(i % 2 == 0 ? "a x" : "b x", greeter.Greet("x"));
                Assert.NotEmpty(lab.Packet.GetInstances());
            }

            return GC.GetTotalMemory(true);
        }

        var before = Run(20);
        var after = Run(100);

        Assert.True(after - before < 512 * 1024, $"grew by {(after - before) / 1024} KiB in 100 swaps");
        Assert.Single(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == module);
    }

    [Fact]
    public void ANewBackgroundJob_StartsAfterTheSwap_AndOthersAreNotStartedTwice()
    {
        const string job = """
                           public class WORDJob : IJob, IDisposable
                           {
                               public JobSchedule Schedule => JobSchedule.Startup;
                               public int Priority => 0;
                               public void Start(JobArgs args) => Journal.Add("start WORD");
                               public void Dispose() => Journal.Add("dispose WORD");
                           }
                           """;
        using var lab = new Lab();
        lab.Swap(job.Replace("WORD", "Other"), "Test.Other");
        lab.Swap(job.Replace("WORD", "One"));
        var jobs = new Fluint.Tasks.Base.JobManager(lab.Packet);
        jobs.Invoke(Layer.Jobs.JobSchedule.Startup);
        Assert.Equal(2, Journal.Take().Length);

        lab.Swap(job.Replace("WORD", "Two"));

        Assert.Equal(["dispose One", "start Two"], Journal.Take());
        GC.KeepAlive(jobs);
    }
}
