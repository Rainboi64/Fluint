//
// ArticleTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.RegularExpressions;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What docs/articles/living-things.md says to try works.</summary>
public sealed partial class ArticleTests : IDisposable
{
    private readonly ScriptHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    [Fact]
    public void TheTowerOfTheArticleGrows()
    {
        var script = Blocks().Matches(Article()).Select(match => match.Groups[1].Value).Single(text => text.Contains("A tower.", StringComparison.Ordinal));
        _host.Write("scripts/tower.script", script);
        _host.Do("""{"op":"grow","script":"tower","position":[1,2,3],"name":"tower"}""");
        var pieces = Grown("tower").Pieces;
        Assert.Equal(["floor 1", "floor 2", "floor 3"], pieces.Select(piece => piece.Name.Path));
    }

    [Fact]
    public void WhatTheArticleSaysToTryWorks()
    {
        _host.Write("scripts/leafy-tree.script", ScriptHost.Sample("leafy-tree"));
        var states = new List<ChangeState?>();
        foreach (var line in Article().Split('\n').Where(line => line.StartsWith("level-edit {", StringComparison.Ordinal)))
        {
            _host.Do(line["level-edit ".Length..]);
            Assert.True(Grown("oak").Pieces.Length > 20);
            states.Add(_host.Level.Growths.ChangeOf(Id("oak"), new PieceName("trunk/branch 1/branch 2")) is { } change ? _host.Level.Growths.StateOf(change) : null);
        }

        // Planted, made higher, a branch taken away, and grown from another seed, still without the branch.
        Assert.Equal([null, null, ChangeState.Removed, ChangeState.Removed], states);
    }

    private StableId Id(string name)
    {
        return _host.Level.IdOf(Assert.Single(_host.Level.FindByName(name)));
    }

    private Growth Grown(string name)
    {
        _host.Packet.GetSingleton<IPrefabs>().Update(_host.Level, TimeSpan.MaxValue);
        var growth = _host.Level.Growths.Of(Id(name));
        Assert.Null(growth.Problem);
        return growth;
    }

    private static string Article()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Fluint.sln")))
        {
            root = root.Parent;
        }

        return File.ReadAllText(Path.Combine(root.FullName, "docs/articles/living-things.md"));
    }

    [GeneratedRegex("```json\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Blocks();
}
