//
// ScriptGrowth.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Modularity;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Engine;

/// <summary>Prepares scripts that grow living things. <see cref="IGrowthCalculator" /> runs them.</summary>
public sealed class ScriptGrowth(ModulePacket packet, IScriptChecker checker, IScriptFormat format, ICellGridFactory grids, ICoreScheduler scheduler, IVirtualFileSystem? project = null,
    IConfigurationManager? configuration = null) : IScriptGrowth, IModuleUser
{
    // Brushing sets hundreds of the same thing. Making the code takes longer than growing most of them.
    private const int MostKept = 32;

    private readonly Lock _gate = new();
    private readonly InstancedView<Dictionary<string, BoxMethod>> _methods = packet.ViewInstances(BoxMethod.Find);
    private readonly Dictionary<(string Path, string Fingerprint), ScriptProgram> _programs = [];
    private readonly ScriptFinder _scripts = new(checker, format, project, configuration);
    private int _holds;

    public string FingerprintOf(string path)
    {
        var methods = _methods.Value;
        var seen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var waiting = new Queue<string>([path]);
        while (waiting.TryDequeue(out var next))
        {
            if (seen.ContainsKey(next))
            {
                continue;
            }

            var script = _scripts.Load(next);
            seen.Add(next, Convert.ToHexString(SHA256.HashData(format.Write(script))));
            foreach (var kind in script.Boxes.Select(box => box.Kind))
            {
                if (ScriptFiles.IsFunctionElsewhere(kind, out var other, out _))
                {
                    waiting.Enqueue(other);
                }
                else if (methods.GetValueOrDefault(kind)?.Method.Module is { } module)
                {
                    // A new version of a module has another id, also when only the inside of a method was changed.
                    seen[kind] = module.ModuleVersionId.ToString();
                }
            }
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', seen.Select(pair => $"{pair.Key} {pair.Value}")))))[..16];
    }

    public PropertyMap SettingsOf(string path)
    {
        return _scripts.Load(path).Variables.Where(variable => variable.IsSetting).Aggregate(PropertyMap.Empty,
            (map, variable) => map.With(variable.Name, variable.Default ?? ScriptTypes.Write((ScriptTypes.Find(variable.Type) ?? ScriptTypes.Number).Nothing)));
    }

    public ImmutableArray<StrokeKind> TakesOf(string path)
    {
        var methods = _methods.Value;
        return [.. _scripts.Load(path).Boxes.SelectMany(box => methods.GetValueOrDefault(box.Kind)?.Event?.Grows ?? []).Distinct().Order()];
    }

    public IGrowingSimulation Prepare(GrowthStart start, RunLimits limits, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(limits);
        var program = ProgramOf(start, limits);
        var kind = KindFor(start, program);
        if (program.Events.FirstOrDefault(one => one.Event.Repeats) is { } again)
        {
            throw new ScriptException(again.Event.Name, "It happens again and again, so the thing would never be fully grown.", "Use one that happens once.");
        }

        var grid = program.Script.Grid is { } info ? grids.Create(info) : null;
        var simulation = new ScriptSimulation(new NoWorld(), grid, SeededDice.Mix(0x47524F57, (ulong)start.Seed), start.Settings, limits, scheduler, limits.CoresFor(start.Cores), stopping)
        {
            GrownFrom = start.From, On = new GrowthSurface(start.On, stopping), Happens = one => one.Grows.Length == 0 || one.Grows.Contains(kind)
        };
        simulation.Use(program);
        return simulation;
    }

    /// <inheritdoc />
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        lock (_gate)
        {
            _holds++;
            _programs.Clear();
        }

        return new Hold(this);
    }

    private ScriptProgram ProgramOf(GrowthStart start, RunLimits limits)
    {
        if (start.Script != null)
        {
            return Compile(start.Script);
        }

        var key = (start.Path, FingerprintOf(start.Path));
        lock (_gate)
        {
            if (_programs.TryGetValue(key, out var known))
            {
                return known;
            }
        }

        var program = Compile(_scripts.Load(start.Path));
        lock (_gate)
        {
            if (_holds == 0)
            {
                if (_programs.Count >= MostKept)
                {
                    _programs.Clear();
                }

                _programs[key] = program;
            }
        }

        return program;

        ScriptProgram Compile(ScriptDocument script)
        {
            return _scripts.Compile(start.Path, script, limits, [], out var problems) ?? throw ScriptProblem.ToException("script", start.Path, problems);
        }
    }

    /// <summary>Which of its events this is for.</summary>
    private static StrokeKind KindFor(GrowthStart start, ScriptProgram program)
    {
        var takes = program.Events.SelectMany(one => one.Event.Grows).Distinct().Order().ToList();
        var kind = start.From.Kind;
        if (takes.Contains(kind))
        {
            return kind;
        }

        // An area does not mind that it also has a height.
        return kind == StrokeKind.Volume && takes.Contains(StrokeKind.Area) ? StrokeKind.Area
            : takes.Count == 0 ? throw new LevelEditException("script_grows_nothing", $"\"{start.Path}\" has no event that grows something, such as \"grow-from-point\".", "Start it on the level with script-start instead.")
            : throw new LevelEditException("flow_takes", $"\"{start.Path}\" grows from {string.Join(" or ", takes.Select(NameOf))}, and this is {NameOf(kind)}.", "Paint it another way, or use a script that takes this.");

        static string NameOf(StrokeKind kind)
        {
            return kind switch
            {
                StrokeKind.Point => "a point",
                StrokeKind.Line => "a line",
                StrokeKind.Area => "an area",
                _ => "an area with a height"
            };
        }
    }

    /// <summary>A living thing grows where there is nothing else.</summary>
    private sealed class NoWorld : IPlayWorld
    {
        public int Alive => 0;

        public WorldObject? Find(int id)
        {
            return null;
        }

        public bool FindIn(in LevelBounds bounds, int except, List<int>? found)
        {
            return false;
        }

        public FlowBatch All()
        {
            return new FlowBatch(FlowKind.Block, 0, 0);
        }

        public Action Decide(IReadOnlyList<WorldRequest> requests, ulong seed, int mostMade)
        {
            return static () => { };
        }

        public int Find(string name)
        {
            return -1;
        }

        public int MadeFor(int request)
        {
            return -1;
        }

        public ulong AddTo(ulong print)
        {
            return print;
        }
    }

    private sealed class Hold(ScriptGrowth owner) : IDisposable
    {
        private int _isOver;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isOver, 1) == 0)
            {
                lock (owner._gate)
                {
                    owner._holds--;
                }
            }
        }
    }
}
