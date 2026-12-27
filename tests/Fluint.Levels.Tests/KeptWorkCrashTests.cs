//
// KeptWorkCrashTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Storage;
using Fluint.Storage;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Real programs that are killed hard in the middle of work, and another one that starts after them.</summary>
public sealed class KeptWorkCrashTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fluint-crash-").FullName;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    [Fact]
    public void AKilledProgram_LeavesItsLastWork_AndTheFileAsItWas()
    {
        var (project, before) = Project(3);
        using var program = new Victim(Kept, project, speed: 1, most: 5);
        Patient.Until(() => program.Built == 5 && Copies().Length == 1);
        // As long as it lives, nobody else is offered anything.
        Assert.Empty(Look(project, kept => kept.Offers));
        program.Kill();
        Look(project, kept =>
        {
            var offer = Assert.Single(kept.Offers);
            Assert.Equal("levels/tower.level", Assert.Single(offer.Levels).Path);
            return offer;
        });
        Assert.Equal(5, BuiltIn(project));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(project, "levels", "tower.level")));
    }

    [Fact]
    public void OfTwoPrograms_OnlyTheOneThatWasKilledIsOffered()
    {
        var (first, _) = Project(2, "first");
        var (second, _) = Project(2, "second");
        using var alive = new Victim(Kept, first, speed: 10, most: 3);
        using var killed = new Victim(Kept, second, speed: 10, most: 4);
        Patient.Until(() => Copies().Length == 2);
        killed.Kill();
        Assert.Equal(second, Look(first, kept => Assert.Single(kept.Offers).Folder));
        Assert.Equal(2, Copies().Length);
        alive.Kill();
        Assert.Equal(2, Look(first, kept => kept.Offers.Count));
    }

    /// <summary>Somebody who works without a pause, on a level that takes a while to write, killed while a file is half written and at any other moment.</summary>
    [Fact]
    public void KilledInTheMiddleOfWriting_ThereIsAlwaysAWholeCopy()
    {
        var (project, _) = Project(4000);
        var (half, faults) = (0, new List<string>());
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 3 }, round =>
        {
            var folder = Path.Combine(_root, "rounds", $"{round}");
            const double speed = 60; // 15 seconds are a quarter of one.
            using var program = new Victim(folder, project, speed, 0);
            // The first copy has to be there, or there is nothing to look for yet.
            Patient.Until(() => Copies(folder).Length == 1);
            var random = new Random(round);
            if (round % 4 == 0)
            {
                Thread.Sleep(random.Next(400));
            }
            else
            {
                // The file has another name until all of it is there.
                SpinWait.SpinUntil(() => Directory.EnumerateFiles(folder, "*.part", SearchOption.AllDirectories).Any(), 5000);
                Thread.SpinWait(random.Next(20_000));
            }

            program.Kill();
            var wasHalf = Directory.EnumerateFiles(folder, "*.part", SearchOption.AllDirectories).Any();
            using var files = new KeptFiles(folder);
            using var host = new TestHost(workspace: new LevelWorkspace(project), more: services => services.AddInstance<IKeptFiles>(files));
            var kept = host.Packet.GetSingleton<IKeptWork>();
            lock (faults)
            {
                half += wasHalf ? 1 : 0;
                if (kept.Offers is not [var offer])
                {
                    faults.Add($"round {round}: {kept.Offers.Count} offers, {kept.Problem}");
                    return;
                }

                kept.Open(offer);
                var numbers = Numbers(host.Workspace.Current!);
                if (host.Workspace.Current!.Objects().Count != 4000 + numbers.Count || !numbers.SequenceEqual(Enumerable.Range(0, numbers.Count)) || numbers.Count == 0)
                {
                    faults.Add($"round {round}: {numbers.Count} of {program.Built} blocks, and they are not the first ones");
                }
            }
        });
        Assert.Empty(faults);
        Assert.True(half >= 4, $"Only {half} were killed while they wrote.");
    }

    private string Kept => Path.Combine(_root, "kept");

    private string[] Copies(string? folder = null)
    {
        return Directory.Exists(folder ?? Kept) ? Directory.GetFiles(folder ?? Kept, "*.kept", SearchOption.AllDirectories) : [];
    }

    private (string Folder, byte[] Level) Project(int blocks, string name = "project")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        using var host = new TestHost(workspace: new LevelWorkspace(folder));
        var level = host.Documents.Create();
        using var _ = new Level(host, level);
        for (var i = 0; i < blocks; i += 500)
        {
            var some = Enumerable.Range(i, Math.Min(500, blocks - i)).Select(n => $$"""{"op":"create_box","name":"old-{{n}}","min":[{{n % 60 * 2}},0,{{n / 60 * 2}}],"max":[{{n % 60 * 2 + 1}},1,{{n / 60 * 2 + 1}}]}""");
            Assert.True(host.Editor.ExecuteJson(level.OpenSession("builder"), $"[{string.Join(',', some)}]").Ok);
        }

        host.Documents.Save(level, "levels/tower.level");
        return (folder, File.ReadAllBytes(Path.Combine(folder, "levels", "tower.level")));
    }

    // Another program, for a moment.
    private T Look<T>(string project, Func<IKeptWork, T> look)
    {
        using var files = new KeptFiles(Kept);
        using var host = new TestHost(workspace: new LevelWorkspace(project), more: services => services.AddInstance<IKeptFiles>(files));
        return look(host.Packet.GetSingleton<IKeptWork>());
    }

    private int BuiltIn(string project)
    {
        using var files = new KeptFiles(Kept);
        using var host = new TestHost(workspace: new LevelWorkspace(project), more: services => services.AddInstance<IKeptFiles>(files));
        var kept = host.Packet.GetSingleton<IKeptWork>();
        kept.Open(kept.Offers[0]);
        Assert.True(host.Workspace.Current!.IsModified);
        return Numbers(host.Workspace.Current).Count;
    }

    private static List<int> Numbers(LevelDocument level)
    {
        return [.. level.Objects().Select(level.NameOf).Where(name => name.StartsWith("built-", StringComparison.Ordinal)).Select(name => int.Parse(name[6..])).Order()];
    }

    /// <summary>See tests/Fluint.Levels.Tests.Crash.</summary>
    private sealed class Victim : IDisposable
    {
        private readonly Process _process;
        private volatile int _built;

        public Victim(string kept, string project, double speed, int most)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var argument in new[] { Path.Combine(AppContext.BaseDirectory, "Fluint.Levels.Tests.Crash.dll"), kept, project, "levels/tower.level", FormattableString.Invariant($"{speed}"), $"{most}" })
            {
                start.ArgumentList.Add(argument);
            }

            _process = Process.Start(start)!;
            _process.OutputDataReceived += (_, line) =>
            {
                if (int.TryParse(line.Data?.Split(' ')[0], out var number))
                {
                    _built = number;
                }
            };
            _process.BeginOutputReadLine();
        }

        public int Built => _built;

        /// <summary>As <c>kill -9</c>: it is told nothing.</summary>
        public void Kill()
        {
            _process.Kill();
            _process.WaitForExit();
        }

        public void Dispose()
        {
            if (!_process.HasExited)
            {
                Kill();
            }

            _process.Dispose();
        }
    }
}
