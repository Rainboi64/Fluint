//
// FinderTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Fluint.Layer.Modularity;
using Fluint.Layer.Storage;
using Xunit;

namespace Fluint.Commander.Tests;

public sealed class FinderTests : IDisposable
{
    private static readonly CommandCaller Person = CommandCaller.Person("Ann");

    private readonly Program _program;
    private readonly Shelf _shelf = new();
    private readonly IApplicationStorage _storage = Memory.New();

    public FinderTests()
    {
        _program = new Program(false, services: services =>
        {
            services.AddInstance(_shelf);
            services.AddInstance(_storage);
            services.AddModule(typeof(ShelfSource));
            services.AddModule(typeof(OtherSource));
        });
    }

    private IFinder Finder => _program.Packet.GetSingleton<IFinder>();

    public void Dispose()
    {
        _program.Dispose();
    }

    [Theory]
    [InlineData("wall", "wall,wallpaper,old wall")]
    [InlineData("wlal", "wall")]
    [InlineData("door front", "front door")]
    [InlineData("fd", "front door")]
    [InlineData("pap", "wallpaper")]
    public void NamesAreFoundWithPartsMistakesAndFirstLetters_BestFirst(string words, string expected)
    {
        _shelf.Names = ["old wall", "floor", "wallpaper", "wall", "front door"];
        var found = Names(Finder.FindNow(words));
        Assert.Equal(expected.Split(','), found.Take(expected.Split(',').Length));
        Assert.DoesNotContain("floor", found);
    }

    [Fact]
    public void WhatWasUsedLastComesFirst_AlsoAfterARestart_AndOnlyFromThePerson()
    {
        _shelf.Names = [.. Enumerable.Range(1, 9).Select(i => $"wall {i}")];
        Assert.Equal("wall 1", Names(Finder.FindNow("wall"))[0]);
        Choose("wall 7", CommandCaller.Agent("Claude", "1"));
        Assert.Equal("wall 1", Names(Finder.FindNow("wall"))[0]);
        Assert.Empty(Finder.FindNow("").Groups);

        Choose("wall 7", Person);
        Choose("wall 5", Person);
        Assert.Equal(["wall 5", "wall 7", "wall 1"], Names(Finder.FindNow("wall")).Take(3));
        using var again = _program.Restart();
        Assert.Equal(["wall 5", "wall 7"], Names(again.GetSingleton<IFinder>().FindNow("")));

        // One that is not there any more is not offered.
        _shelf.Names = ["wall 7"];
        Assert.Equal(["wall 7"], Names(again.GetSingleton<IFinder>().FindNow("")));
    }

    [Fact]
    public void NothingFoundIsAnAnswerToo()
    {
        _shelf.Names = ["wall"];
        var results = Finder.FindNow("zzzzqq");
        Assert.True(results.IsDone);
        Assert.Empty(Names(results));
        Assert.Empty(results.Problems);
    }

    [Fact]
    public void ASourceThatThrowsIsSaid_AndTheOthersStillAnswer()
    {
        (_shelf.Names, _shelf.Others) = (["wall"], null);
        var results = Finder.FindNow("wall");
        Assert.True(results.IsDone);
        Assert.Equal(["wall"], Names(results));
        Assert.Contains("the other shelf fell over", Assert.Single(results.Problems));

        // It is asked again, and what is right by then is shown.
        _shelf.Others = ["walls"];
        Assert.Contains("walls", Names(Finder.FindNow("wal")));

        _shelf.Search = _ => throw new InvalidOperationException("broken search");
        results = Finder.FindNow("walls");
        Assert.Contains("walls", Names(results));
        Assert.Contains("broken search", Assert.Single(results.Problems));
    }

    [Fact]
    public async Task ASlowSourceNeverHoldsUpTheOthers_AndOnlyTheNewestWordsWait()
    {
        using var gate = new ManualResetEventSlim();
        var (searched, running, most) = (new List<string>(), 0, 0);
        _shelf.Search = request =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            lock (searched)
            {
                searched.Add(request.Words.Text);
            }

            gate.Wait(TimeSpan.FromSeconds(20));
            Interlocked.Decrement(ref running);
            return [new Found("slow", $"slow {request.Words.Text}", 50)];
        };
        _shelf.Others = ["wall"];
        var time = Stopwatch.StartNew();
        foreach (var words in new[] { "w", "wa", "wal", "wall" })
        {
            Finder.Find(words);
        }

        Assert.True(time.ElapsedMilliseconds < 200, $"{time.ElapsedMilliseconds} ms");
        await Program.Until(() => Names(Finder.Find("wall")).Contains("wall"));
        Assert.False(Finder.Find("wall").IsDone);
        await Program.Until(() => Finder.Find("wall").Problems.Any(problem => problem.Contains("Shelf")));

        gate.Set();
        await Program.Until(() => Finder.Find("wall").IsDone);
        Assert.Contains("slow wall", Names(Finder.Find("wall")));
        Assert.Equal(1, most);
        Assert.Equal(["w", "wall"], searched);
        Assert.Empty(Finder.Find("wall").Problems);
    }

    [Fact]
    public void FiftyThousandNamesAreQuick()
    {
        _shelf.Names = [.. Enumerable.Range(0, 50_000).Select(i => $"{(i % 3 == 0 ? "brick" : "stone")} wall {i}")];
        Finder.FindNow("a");
        foreach (var words in new[] { "b", "br", "brick 4711", "wlal 4711", "zzzz" })
        {
            var time = Stopwatch.StartNew();
            Finder.Find(words);
            var onThisThread = time.Elapsed.TotalMilliseconds;
            Finder.FindNow(words);
            Assert.True(onThisThread < 20, $"{words}: {onThisThread} ms of the frame");
            Assert.True(time.ElapsedMilliseconds < 1000, $"{words}: {time.ElapsedMilliseconds} ms");
        }

        Assert.Equal("brick wall 4710", Names(Finder.FindNow("brick 4710"))[0]);
    }

    [Fact]
    public async Task ChoosingThatFailsIsAnOutcome()
    {
        _shelf.Names = ["wall"];
        _shelf.OnChoose = (_, _) => throw new InvalidOperationException("it fell");
        Assert.Equal(new FoundOutcome("wall: it fell", true), await Choose("wall", Person));
        _shelf.OnChoose = async (_, _) =>
        {
            await Task.Delay(10);
            throw new InvalidOperationException("later");
        };
        Assert.Equal(new FoundOutcome("wall: later", true), await Choose("wall", Person));
        var gone = await Finder.Choose(new FoundIn("nobody", new Found("x", "X")), new FoundChoice(Person, new Dictionary<string, string>()));
        Assert.True(gone.IsProblem);
    }

    [Fact]
    public async Task BeforeAModuleIsReplacedNothingOfItRuns()
    {
        using var gate = new ManualResetEventSlim();
        _shelf.Search = request =>
        {
            gate.Wait(TimeSpan.FromSeconds(20));
            return [];
        };
        Finder.Find("wall");
        var user = (IModuleUser)Finder;
        Assert.Throws<ModuleException>(() => user.StopUsing([], TimeSpan.FromMilliseconds(50)));

        // It goes on as before.
        gate.Set();
        await Program.Until(() => Finder.Find("wall").IsDone);
        (_shelf.Search, _shelf.Names) = (null, ["wall"]);
        using (user.StopUsing([], TimeSpan.FromSeconds(5)))
        {
            Assert.False(Finder.Find("wall").IsDone);
            Assert.Empty(Names(Finder.Find("wall")));
        }

        Assert.Equal(["wall"], Names(Finder.FindNow("wall")));
    }

    private Task<FoundOutcome> Choose(string name, CommandCaller by)
    {
        var found = Finder.FindNow(name).Groups.SelectMany(group => group.Items).First(item => item.Item.Id == name);
        return Finder.Choose(found, new FoundChoice(by, new Dictionary<string, string>()));
    }

    private static List<string> Names(FindResults results)
    {
        return [.. results.Groups.Where(group => group.Title != "Commands").SelectMany(group => group.Items).Select(item => item.Item.Title)];
    }
}
