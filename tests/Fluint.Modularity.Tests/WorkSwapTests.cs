//
// WorkSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Modularity;
using Fluint.Layer.Work;
using Fluint.Modularity.Base;
using Fluint.Work.Base;
using Xunit;
using Assert = Xunit.Assert;

namespace Fluint.Modularity.Tests;

/// <summary>Swaps of modules whose code is running in the background: job handlers, the queue itself, servers.</summary>
public sealed class WorkSwapTests
{
    private const string QueueModule = "Test.Queue";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    // BODY runs when the job runs. The first version waits until it is told to stop.
    private const string Handler = """
                                   public class SlowHandler : Fluint.Layer.Work.IWorkHandler
                                   {
                                       public string Name => "slow";

                                       public async System.Threading.Tasks.Task<object> RunAsync(
                                           Fluint.Layer.Work.IWorkContext work, CancellationToken cancellation)
                                       {
                                           Journal.Add("run");
                                           BODY
                                       }
                                   }
                                   """;

    private static Lab NewLab(bool shippedQueue)
    {
        return new Lab(services =>
        {
            services.AddInstance(DispatchProxy.Create<ILogger, Silent>());

            if (shippedQueue)
            {
                services.MapSingleton<IWorkQueue, WorkQueue>();
            }
            else
            {
                services.MapSingleton<IModuleWorkshop, ModuleWorkshop>();
            }
        });
    }

    [Fact]
    public async Task AJobRunningInAReplacedModule_IsInterrupted_AndRunByTheNewVersion()
    {
        using var lab = NewLab(true);
        lab.Swap(Handler.Replace("BODY", "await System.Threading.Tasks.Task.Delay(-1, cancellation); return null;"));
        var queue = lab.Packet.GetSingleton<IWorkQueue>();
        queue.Start();
        var id = Add(queue);
        await Until(() => queue.Get(id).State == WorkState.Active && Journal.Take().Length == 1);

        lab.Swap(Handler.Replace("BODY", "await System.Threading.Tasks.Task.Yield(); return new { by = \"two\" };"));

        var done = await queue.WaitAsync(id).WaitAsync(Patience);
        Assert.Equal((WorkState.Completed, "two", 0),
            (done.State, done.Result!.Value.GetProperty("by").GetString(), done.FailedAttempts));
        Assert.Contains(queue.Logs(id), line => line.Message.Contains("is being replaced"));
    }

    [Fact]
    public async Task AJobThatDoesNotStop_CancelsTheSwap()
    {
        using var lab = NewLab(true);
        lab.Swap(Handler.Replace("BODY",
            "while (!Switch.On) await System.Threading.Tasks.Task.Delay(5); return new { by = \"one\" };"));
        var queue = lab.Packet.GetSingleton<IWorkQueue>();
        Switch.On = false;
        queue.Start();
        var id = Add(queue);
        await Until(() => queue.Get(id).State == WorkState.Active && Journal.Take().Length == 1);

        var next = lab.Add(Handler.Replace("BODY", "await System.Threading.Tasks.Task.Yield(); return new { by = \"two\" };"));
        var refused = lab.Swapper.Swap(Lab.Module, next);

        Assert.False(refused.Succeeded);
        Assert.Contains($"A job is still running in it (slow, {id})", refused.Error);

        Switch.On = true;
        Assert.Equal("one", (await queue.WaitAsync(id).WaitAsync(Patience)).Result!.Value.GetProperty("by").GetString());
        var second = lab.Swapper.Swap(Lab.Module, next);
        Assert.True(second.Succeeded, second.ToString());
        Assert.True(second.Unload!.Collected, second.ToString());
    }

    [Fact]
    public async Task TheQueueItself_CanBeReplaced_AndCarriesOnWithTheSameJobs()
    {
        using var lab = NewLab(false);
        CopySource("Fluint.Work.Base", Path.Combine(lab.Source, QueueModule));
        var workshop = lab.Packet.GetSingleton<IModuleWorkshop>();
        var first = lab.Swapper.Swap(QueueModule, workshop.Build(QueueModule).Version!.Value);
        Assert.True(first.Succeeded, first.ToString());
        var queue = lab.Packet.GetSingleton<IWorkQueue>();
        queue.Start();
        var id = Add(queue); // Nobody can run it yet.

        File.AppendAllText(Path.Combine(lab.Source, QueueModule, "WorkQueue.cs"), "internal class Changed;");
        var report = lab.Swapper.Swap(QueueModule, workshop.Build(QueueModule).Version!.Value);

        Assert.True(report.Succeeded, report.ToString());
        Assert.Empty(report.Warnings);
        Assert.True(report.Unload!.Collected, report.ToString());
        lab.Swap(Handler.Replace("BODY", "await System.Threading.Tasks.Task.Yield(); return null;"));
        Assert.Equal(WorkState.Completed, (await queue.WaitAsync(id).WaitAsync(Patience)).State);
    }

    [Fact]
    public void AServerThatASwapBringsIn_IsStarted()
    {
        const string server = """
                              public class Server : Fluint.Layer.Commands.ICommandServer, IDisposable
                              {
                                  public void Start() => Journal.Add("start WORD");
                                  public void Dispose() => Journal.Add("stop WORD");
                              }
                              """;
        using var lab = new Lab();
        CommandServers.StartAll(lab.Packet);
        CommandServers.StartAll(lab.Packet);

        lab.Swap(server.Replace("WORD", "one"));
        lab.Swap(server.Replace("WORD", "two"));

        Assert.Equal(["start one", "stop one", "start two"], Journal.Take());
    }

    // Under another name, because the tests are linked to the real one, which makes it part of the program.
    private static void CopySource(string module, string target, [CallerFilePath] string thisFile = "")
    {
        var source = Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src", module);
        Directory.CreateDirectory(Path.Combine(target, "lib"));

        foreach (var file in Directory.GetFiles(source, "*.cs"))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        File.Copy(Path.Combine(AppContext.BaseDirectory, "Cronos.dll"), Path.Combine(target, "lib", "Cronos.dll"));
    }

    private static string Add(IWorkQueue queue)
    {
        return queue.Add(new WorkRequest { Name = "slow", Origin = new WorkOrigin(WorkOriginKind.Person, "tester") }).Item.Id;
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var end = DateTime.UtcNow + Patience; !condition(); await Task.Delay(5))
        {
            Assert.True(DateTime.UtcNow < end, "It did not happen.");
        }
    }

    public class Silent : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
        {
            return null;
        }
    }
}

/// <summary>Something a test can turn on for code in a module.</summary>
public static class Switch
{
    public static volatile bool On;
}
