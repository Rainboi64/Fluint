//
// CommanderSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Commander;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;
using Fluint.Layer.UI.Panels;
using Xunit;
using Assert = Xunit.Assert;

namespace Fluint.Modularity.Tests;

/// <summary>What can be found comes and goes with its module, also while the box is open.</summary>
public class CommanderSwapTests
{
    private static string Source(string name, string choose = "return Fluint.Layer.Finding.FoundOutcome.Done;")
    {
        return $$"""
                 public class TestSource : Fluint.Layer.Finding.IFindSource
                 {
                     private static readonly string[] Names = ["{{name}}"];
                     public string Id => "test";
                     public string Title => "Test";
                     public Func<Fluint.Layer.Finding.FindRequest, IReadOnlyList<Fluint.Layer.Finding.Found>> Look() =>
                         request => request.Best(Names, one => one, one => (one, null), (one, match) => new Fluint.Layer.Finding.Found(one, one, match.Score) { Marked = match.Marked });
                     public System.Threading.Tasks.Task<Fluint.Layer.Finding.FoundOutcome> Choose(Fluint.Layer.Finding.Found found, Fluint.Layer.Finding.FoundChoice choice) { {{choose}} }
                 }
                 """;
    }

    [Fact]
    public void ASourceIsReplacedWhileTheBoxIsOpen_AndTheOldOneLeavesTheMemory()
    {
        using var lab = new Lab(services =>
        {
            services.AddInstance(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-find-").FullName));
            foreach (var type in new[] { typeof(Finder), typeof(PanelSource), typeof(CommandSource), typeof(CommanderBox), typeof(CommanderLine) })
            {
                services.AddModule(type);
            }
        });
        Open(lab);

        // Swap also checks that the old version has left the memory.
        lab.Swap(Source("old wall"));
        Assert.Equal("old wall", Find(lab));
        lab.Swap(Source("new wall", "return System.Threading.Tasks.Task.Run(() => new Fluint.Layer.Finding.FoundOutcome(\"chosen\"));"));
        Assert.Equal("new wall", Find(lab));
        Assert.Equal("chosen", Choose(lab));
        Assert.True(IsOpen(lab));

        lab.Swap(Source("wall", "throw new InvalidOperationException(\"no\");"));
        Assert.Equal("wall: no", Choose(lab));
        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Null(Find(lab));
        Assert.Empty(lab.Swapper.CheckUnloads());
    }

    [Fact]
    public void WhileASearchDoesNotEndNothingIsReplaced_AndSearchingGoesOn()
    {
        using var gate = new ManualResetEventSlim();
        using var lab = new Lab(services =>
        {
            services.AddInstance(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-find-").FullName));
            services.AddInstance(gate);
            services.AddModule(typeof(SlowSource));
        });
        using var finder = new Finder(lab.Packet, lab.Packet.Resolve<LevelWorkspace>(), lab.Packet.GetSingleton<IBackground>());
        SlowSource.Began.Reset();
        finder.Find("wall");
        Assert.True(SlowSource.Began.Wait(Patient.Limit)); // One that has not begun would simply not begin.
        Assert.Throws<ModuleException>(() => finder.StopUsing([], TimeSpan.FromMilliseconds(50)));

        gate.Set();
        Assert.Single(FindAll(finder).Groups);
        using (finder.StopUsing([], Patient.Limit))
        {
            Assert.Empty(finder.Find("wall").Groups);
            Assert.False(finder.Find("wall").IsDone);
        }

        Assert.Single(FindAll(finder).Groups);
    }

    /// <summary>Does not listen when it is asked to stop.</summary>
    public sealed class SlowSource(ManualResetEventSlim gate) : IFindSource
    {
        public static readonly ManualResetEventSlim Began = new();

        public string Id => "slow";

        public string Title => "Slow";

        public Func<FindRequest, System.Collections.Generic.IReadOnlyList<Found>> Look()
        {
            return Search;
        }

        public System.Threading.Tasks.Task<FoundOutcome> Choose(Found found, FoundChoice choice)
        {
            return FoundOutcome.Done;
        }

        private System.Collections.Generic.IReadOnlyList<Found> Search(FindRequest request)
        {
            Began.Set();
            gate.Wait(Patient.Limit);
            return [new Found("wall", "wall", 1)];
        }
    }

    // In methods of their own, so that no hidden local variable of the test holds the module.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Open(Lab lab)
    {
        lab.Packet.GetInstances<IEditorPanel>().OfType<IPanelOverlay>().OfType<CommanderBox>().Single().Open();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsOpen(Lab lab)
    {
        return lab.Packet.GetInstances<IEditorPanel>().OfType<IPanelOverlay>().OfType<CommanderBox>().Single().IsOpen;
    }

    // FindNow gives up after a second.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static FindResults FindAll(IFinder finder)
    {
        Patient.Until(() => finder.FindNow("wall").IsDone);
        return finder.FindNow("wall");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? Find(Lab lab)
    {
        return FindAll(lab.Packet.GetSingleton<IFinder>()).Groups.Where(group => group.Title == "Test").SelectMany(group => group.Items).SingleOrDefault()?.Item.Title;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Choose(Lab lab)
    {
        var finder = lab.Packet.GetSingleton<IFinder>();
        var found = FindAll(finder).Groups.Single(group => group.Title == "Test").Items.Single();
        return finder.Choose(found, new FoundChoice(CommandCaller.Console, new System.Collections.Generic.Dictionary<string, string>())).Result.Text;
    }
}
