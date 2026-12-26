//
// CopyInSlicesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>A level is copied in slices, and people go on with it between them.</summary>
public class CopyInSlicesTests
{
    [Fact]
    public void AChangeInBetweenIsInTheCopy_AndALaterOneIsNot()
    {
        using var host = new TestHost();
        var level = host.Documents.Create();
        var session = level.OpenSession("tester");
        // More than fit in one slice.
        Do(LevelJson.Serialize(Enumerable.Range(0, 300).Select(i => new { op = "create_box", name = $"box-{i}", min = new[] { i * 2, 0, 0 }, max = new[] { i * 2 + 1, 1, 1 } })));
        var copying = level.BeginCopyToRead();
        Assert.False(copying.Continue(TimeSpan.Zero));
        Assert.Throws<InvalidOperationException>(copying.Finish);
        Do("""[{"op": "delete", "objects": ["box-0"]}, {"op": "create_box", "name": "between", "min": [0, 5, 0], "max": [1, 6, 1]}]""");
        while (!copying.Continue(TimeSpan.Zero))
        {
        }

        var wanted = StateOf(level);
        Do("""{"op": "delete", "objects": ["box-1"]}""");
        var copy = copying.Finish();
        Assert.Equal(wanted, StateOf(copy));
        Assert.Single(copy.FindByName("between"));
        Assert.Single(copy.FindByName("box-1"));
        Assert.Empty(copy.FindByName("box-0"));
        Assert.Equal(StateOf(level), StateOf(level.Copy()));

        void Do(string json)
        {
            var result = host.Editor.ExecuteJson(session, json);
            Assert.True(result.Ok, result.Error?.Message);
        }
    }

    private static string StateOf(LevelDocument level)
    {
        return string.Join('\n', level.Registry.TakeSnapshot().Components.Select(record => $"{record.EntityId} {record.TypeName} {LevelJson.Serialize(record.Value)}"));
    }
}
