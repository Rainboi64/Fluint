//
// Grower.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Growing;

/// <summary>Notices what has to grow, lets <see cref="IFlowCalculator" /> do it in the background, and puts the result into the level.</summary>
/// <remarks>
///     A level belongs to the main thread. So threads only calculate and leave what they have in a <see cref="Job" />;
///     <see cref="Update" />, which the main thread calls, takes it from there.
/// </remarks>
/// <param name="packet">To notice when boxes were replaced.</param>
/// <param name="calculator">Null when no loaded module has it.</param>
/// <param name="project">Where the scripts are.</param>
/// <param name="surfaces">For what grows on other things. Null when no loaded module has it.</param>
public sealed class Grower(ModulePacket packet, IFlowCalculator? calculator = null, IVirtualFileSystem? project = null,
    ISurfaces? surfaces = null) : IGrower, IDisposable
{
    // Each one already uses all cores. With two, a small object does not have to wait for a large one.
    private const int MostThreads = 2;

    // Undo, and copies of the same object, get what is already known. That many pieces of it.
    private const int MostKept = 200_000;

    private readonly Lock _gate = new();
    private readonly ConditionalWeakTable<LevelDocument, Garden> _gardens = [];
    private readonly Dictionary<string, Growth> _kept = new(StringComparer.Ordinal);
    private readonly Queue<string> _keptOrder = [];
    private long _keptPieces;
    private readonly LinkedList<Job> _queue = [];
    private readonly List<Thread> _threads = [];
    private bool _isDisposed;

    public bool Update(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var garden = _gardens.GetOrCreateValue(document);
        var before = document.Growths.Version;
        var mustLook = garden.Jobs.Count > 0 && Collect(document, garden);
        // The content of a prefab counts too, because something can grow on a copy of it.
        var now = (document.Revision, project?.Revision ?? 0, packet.Version, document.Prefabs.Version);
        if (mustLook || garden.Seen != now)
        {
            Look(document, garden);
            garden.Seen = now;
        }

        return document.Growths.Version != before;
    }

    public bool Wait(LevelDocument document, TimeSpan patience)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!_gardens.TryGetValue(document, out var garden))
        {
            return true;
        }

        var clock = Stopwatch.StartNew();
        foreach (var job in garden.Jobs.Values)
        {
            var left = patience == TimeSpan.MaxValue ? Timeout.InfiniteTimeSpan : patience - clock.Elapsed;
            if (!job.HasEnded.Wait(left == Timeout.InfiniteTimeSpan || left > TimeSpan.Zero ? left : TimeSpan.Zero))
            {
                return false;
            }
        }

        return true;
    }

    public void Dispose()
    {
        Thread[] threads;
        lock (_gate)
        {
            _isDisposed = true;
            _queue.Clear();
            threads = [.. _threads];
        }

        foreach (var (_, garden) in _gardens)
        {
            foreach (var job in garden.Jobs.Values)
            {
                job.Cancel();
            }
        }

        // When this module is replaced, the old one can only leave the memory without its threads. The calculator gives up a box
        // that hangs by itself, so this never takes long.
        foreach (var thread in threads)
        {
            thread.Join(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Takes over what threads have done.</summary>
    /// <returns>Whether something can or has to be started now.</returns>
    private bool Collect(LevelDocument document, Garden garden)
    {
        var again = false;
        foreach (var (id, job) in garden.Jobs.ToList())
        {
            var growth = document.Growths.Of(id);
            if (!job.HasEnded.IsSet)
            {
                var (soFar, progress) = job.Look();
                if (progress != growth.Progress)
                {
                    // The old form stays until the new one is whole. With none, everything is better than nothing.
                    document.Growths.Set(id, (growth.Recipe == null && soFar != null ? soFar : growth) with { Progress = progress, Problem = null });
                }

                continue;
            }

            garden.Jobs.Remove(id);
            again |= garden.HasLinks; // Something may have waited for this.
            if (job.Result is { } result)
            {
                Keep(job.Recipe, result);
                Finish(document, id, job.Recipe, result);
            }
            else if (job.Problem is { } problem)
            {
                garden.Failed[id] = (job.Recipe, problem);
                Fail(document, id, problem);
            }
            else
            {
                again = true; // A module was replaced meanwhile.
            }
        }

        return again;
    }

    private void Look(LevelDocument document, Garden garden)
    {
        var fingerprints = new Dictionary<string, (string? Fingerprint, string? Problem)>(StringComparer.Ordinal);
        var links = new GrowthLinks(document);
        var isDone = new Dictionary<Entity, bool>();
        var stack = new Stack<Entity>();
        garden.HasLinks = false;
        garden.FindShared(document);
        foreach (var row in document.Registry.View<Grown>())
        {
            if (isDone.TryAdd(row.Entity, false))
            {
                stack.Push(row.Entity);
            }

            // What is below comes first, however deep. Not by calling itself, because a file can be deeper than the stack.
            while (stack.TryPeek(out var top))
            {
                var next = Below(top).FirstOrDefault(entity => !isDone.GetValueOrDefault(entity));
                if (!next.IsNull && isDone.TryAdd(next, false))
                {
                    stack.Push(next);
                    continue;
                }

                // When the next one is not done and waits in the stack already, it goes in a circle.
                Settle(top, next.IsNull ? null : links.CircleThrough(document.IdOf(top)) ?? "It would grow on itself.");
                isDone[top] = true;
                stack.Pop();
            }
        }

        foreach (var id in garden.Recipes.Keys.Where(id => !document.Registry.TryGetEntity(id, out var entity) || !isDone.ContainsKey(entity)).ToList())
        {
            garden.Drop(id);
            garden.Recipes.Remove(id);
            garden.Failed.Remove(id);
            document.Growths.Set(id, null);
        }

        // The living objects under it. Everything else has its form already.
        IEnumerable<Entity> Below(Entity entity)
        {
            return document.Registry.TryGet<GrownOn>(entity, out var on) ? on.Things.SelectMany(links.Open).Where(document.Registry.Has<Grown>) : [];
        }

        void Settle(Entity entity, string? problem)
        {
            var id = document.IdOf(entity);
            document.Registry.TryGet<Grown>(entity, out var grown);
            if (!fingerprints.TryGetValue(grown.Script, out var script))
            {
                fingerprints.Add(grown.Script, script = FingerprintOf(document, grown.Script));
            }

            var isWaiting = false;
            var isOn = document.Registry.TryGet<GrownOn>(entity, out var on) && on.Things.Length > 0;
            garden.HasLinks |= isOn;
            problem ??= script.Problem ?? (isOn && surfaces == null ? "It grows on something, and the module that knows the outside of things is not loaded." : null);
            foreach (var lower in problem == null ? Below(entity) : [])
            {
                var growth = document.Growths.Of(document.IdOf(lower));
                if (growth.Problem != null || document.Prefabs.Excess.ContainsKey(document.IdOf(lower)))
                {
                    problem = $"{document.NameOf(entity)} waits for {document.NameOf(lower)}, which it grows on and which could not grow.";
                    break;
                }

                isWaiting |= growth.Progress < 1;
            }

            if (problem == null && !isWaiting)
            {
                document.Registry.TryGet<GrownOnGone>(entity, out var gone);
                Grow(document, garden, entity, id, grown, script.Fingerprint!, isOn ? surfaces!.Of(document, on.Things, document.PoseOf(entity), gone, links) : null);
                return;
            }

            garden.Drop(id);
            garden.Recipes.TryAdd(id, default); // So that it is noticed when it is deleted.
            if (problem != null)
            {
                Fail(document, id, problem);
            }
            else if (document.Growths.Of(id) is var old && (old.Problem != null || old.Progress != 0 || old.Recipe == null))
            {
                document.Growths.Set(id, old with { Progress = 0, Problem = null });
            }
        }
    }

    private void Grow(LevelDocument document, Garden garden, Entity entity, StableId id, Grown grown, string script, PlacedSurface? on)
    {
        var from = document.Registry.TryGet<GrownFrom>(entity, out var own) ? own : GrownFrom.Point;
        var recipe = garden.RecipeOf(id, script, grown, from, on?.Fingerprint);
        var growth = document.Growths.Of(id);
        if (garden.Jobs.TryGetValue(id, out var job))
        {
            if (job.Recipe == recipe)
            {
                return;
            }

            garden.Drop(id);
        }

        if (growth.Recipe == recipe)
        {
            if (growth.Problem != null || growth.Progress < 1)
            {
                document.Growths.Set(id, growth with { Problem = null, Progress = 1 }); // Somebody took a change back.
            }
        }
        else if ((garden.Shared.GetValueOrDefault(recipe) ?? _kept.GetValueOrDefault(recipe)) is { } grownBefore)
        {
            Finish(document, id, recipe, grownBefore);
            garden.Shared.TryAdd(recipe, document.Growths.Of(id));
        }
        else if (garden.Failed.TryGetValue(id, out var failed) && failed.Recipe == recipe)
        {
            Fail(document, id, failed.Problem);
        }
        else
        {
            document.Growths.Set(id, growth with { Progress = 0, Problem = null });
            if (!garden.Growing.TryGetValue(recipe, out job) || job.IsCancelled)
            {
                garden.Growing[recipe] = job = new Job(recipe, new FlowGrowth(grown.Script, grown.Seed, grown.Settings, from) { On = on?.Surface });
                Start(job);
            }

            garden.Jobs.Add(id, job);
        }
    }

    private (string? Fingerprint, string? Problem) FingerprintOf(LevelDocument document, string path)
    {
        if (calculator == null)
        {
            return (null, "Nothing can grow, because the module that lets scripts grow is not loaded.");
        }

        if (project != null && path.Length > 0 && ScriptFiles.IsScript(path) && project.Find(path) is not { IsFolder: false } && document.Sharing is { Me: not LevelSharing.HostNumber })
        {
            return (null, $"Your project has no \"{path}\". What it grows is shown as a block until the file is there.");
        }

        try
        {
            return (calculator.FingerprintOf(path), null);
        }
        catch (LevelEditException exception)
        {
            return (null, exception.Hint is { } hint ? $"{exception.Message} {hint}" : exception.Message);
        }
        // This runs on every frame, and the path can come from anybody.
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return (null, $"\"{path}\" cannot be read. {exception.Message}");
        }
    }

    private static void Finish(LevelDocument document, StableId id, string recipe, Growth grown)
    {
        var old = document.Growths.Of(id);
        // The old one when nothing is different, so that nobody draws it again.
        document.Growths.Set(id, (old.Pieces == grown.Pieces || old.Pieces.AsSpan().SequenceEqual(grown.Pieces.AsSpan()) ? old : grown) with { Wires = grown.Wires, Recipe = recipe, Progress = 1, Problem = null, Asked = grown.Asked });
    }

    private static void Fail(LevelDocument document, StableId id, string problem)
    {
        var growth = document.Growths.Of(id);
        if (growth.Problem != problem)
        {
            // Half of a first form says nothing. A whole one stays.
            document.Growths.Set(id, growth with { Problem = problem, Pieces = growth.Recipe == null ? [] : growth.Pieces });
        }
    }

    private void Keep(string recipe, Growth growth)
    {
        if (!_kept.TryAdd(recipe, growth))
        {
            return; // The same recipe gives the same form.
        }

        _keptOrder.Enqueue(recipe);
        _keptPieces += growth.Pieces.Length;
        while (_kept.Count > 1 && _keptPieces > MostKept && _keptOrder.TryDequeue(out var oldest) && _kept.Remove(oldest, out var old))
        {
            _keptPieces -= old.Pieces.Length;
        }
    }

    private void Start(Job job)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            _queue.AddLast(job);
            if (_threads.Count < MostThreads)
            {
                var thread = new Thread(Work) { IsBackground = true, Name = "Grower", Priority = ThreadPriority.BelowNormal };
                _threads.Add(thread);
                thread.Start();
            }
        }
    }

    // A thread ends when there is nothing to do, so a program in which nothing grows has none.
    private void Work()
    {
        while (true)
        {
            Job job;
            lock (_gate)
            {
                if (_queue.First is not { } first)
                {
                    _threads.Remove(Thread.CurrentThread);
                    return;
                }

                job = first.Value;
                _queue.RemoveFirst();
            }

            // While something is dragged, most of them are out of date before it is their turn.

            job.Run(calculator!);
        }
    }

    /// <summary>What is known about the living objects of one level.</summary>
    private sealed class Garden
    {
        public (long Level, long Project, int Modules, long Prefabs) Seen = (-1, -1, -1, -1);

        /// <summary>Whether anything grows on something else.</summary>
        public bool HasLinks;

        public Dictionary<StableId, Job> Jobs
        {
            get;
        } = [];

        /// <summary>What did not work, so that it is not tried again on every change of the level.</summary>
        public Dictionary<StableId, (string Recipe, string Problem)> Failed
        {
            get;
        } = [];

        public Dictionary<StableId, (string Script, Grown Grown, GrownFrom From, string? On, string Recipe)> Recipes
        {
            get;
        } = [];

        /// <summary>By recipe: what one of them has grown already. Things with the same recipe share it, and grow only once.</summary>
        public Dictionary<string, Growth> Shared
        {
            get;
        } = new(StringComparer.Ordinal);

        /// <summary>By recipe: what grows at the moment.</summary>
        public Dictionary<string, Job> Growing
        {
            get;
        } = new(StringComparer.Ordinal);

        public void FindShared(LevelDocument document)
        {
            Shared.Clear();
            Growing.Clear();
            foreach (var job in Jobs.Values)
            {
                Growing.TryAdd(job.Recipe, job);
            }

            foreach (var id in Recipes.Keys)
            {
                if (document.Growths.Of(id) is { Recipe: { } recipe, Progress: 1, Problem: null } whole)
                {
                    Shared.TryAdd(recipe, whole);
                }
            }
        }

        public void Drop(StableId id)
        {
            if (Jobs.Remove(id, out var job) && !Jobs.ContainsValue(job))
            {
                job.Cancel();
            }
        }

        /// <summary>Everything that decides the form, as a short text. Something is dragged on every frame, so it is only worked out when it is needed.</summary>
        public string RecipeOf(StableId id, string script, in Grown grown, in GrownFrom from, string? on)
        {
            if (Recipes.TryGetValue(id, out var known) && known.Script == script && known.Grown == grown && known.From == from && known.On == on)
            {
                return known.Recipe;
            }

            var text = $"{script} {LevelJson.Serialize(grown)} {LevelJson.Serialize(from)}{(on == null ? "" : $" {on}")}";
            var recipe = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            Recipes[id] = (script, grown, from, on, recipe);
            return recipe;
        }
    }

    /// <summary>One object that grows. Written by the thread that calculates, read by the main thread.</summary>
    private sealed class Job(string recipe, FlowGrowth start)
    {
        private readonly CancellationTokenSource _cancel = new();
        private readonly Lock _gate = new();
        private Growth? _soFar;
        private double _progress = 0.01;

        public string Recipe => recipe;

        public bool IsCancelled => _cancel.IsCancellationRequested;

        public ManualResetEventSlim HasEnded
        {
            get;
        } = new();

        public Growth? Result
        {
            get;
            private set;
        }

        public string? Problem
        {
            get;
            private set;
        }

        public void Cancel()
        {
            _cancel.Cancel();
        }

        public (Growth? SoFar, double Progress) Look()
        {
            lock (_gate)
            {
                return (_soFar, _progress);
            }
        }

        public void Run(IFlowCalculator calculator)
        {
            try
            {
                _cancel.Token.ThrowIfCancellationRequested();
                var grown = calculator.Grow(start, Show, _cancel.Token);
                Result = new Growth { Pieces = grown.Pieces, Asked = grown.Asked, Wires = grown.Wires.ToArray() }.Prepare();
            }
            catch (FlowException exception)
            {
                Problem = $"\"{start.Path}\" could not grow. {(exception.Box.Length > 0 ? $"{exception.Box}: " : "")}{exception.Message}{(exception.Hint is { } hint ? $" {hint}" : "")}";
            }
            catch (LevelEditException exception)
            {
                Problem = exception.Message;
            }
            catch (OperationCanceledException)
            {
                // Neither a result nor a problem.
            }
            catch (Exception exception)
            {
                Problem = $"\"{start.Path}\" could not grow. {exception.GetType().Name}: {exception.Message}";
            }
            finally
            {
                HasEnded.Set();
            }
        }

        private void Show(ImmutableArray<Piece> pieces, double progress)
        {
            var soFar = new Growth { Pieces = pieces }.Prepare();
            lock (_gate)
            {
                (_soFar, _progress) = (soFar, progress);
            }
        }
    }
}
