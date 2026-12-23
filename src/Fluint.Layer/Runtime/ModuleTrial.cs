//
// ModuleTrial.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;

namespace Fluint.Layer.Runtime;

/// <summary>
///     The work of the process that is started with <c>--trial</c>: load one new module version, build its
///     classes, run its tests, report, end. If the module crashes or hangs, only this process is lost.
/// </summary>
public static class ModuleTrial
{
    /// <summary>
    ///     The line of output that carries the result starts with this. Everything else on the output is what the
    ///     modules printed.
    /// </summary>
    public const string ResultPrefix = "##fluint-trial ";

    /// <summary>Runs the trial and ends the process.</summary>
    /// <param name="start">Creates the instance manager. Inside, because loading the module may already fail.</param>
    public static void RunAndExit(Func<InstanceManager> start)
    {
        var tests = new List<ModuleTestResult>();
        var problems = new List<string>();

        try
        {
            var manager = start();
            var id = manager.CreateInstance<TrialRuntime>();
            Run(manager, manager.Instances[id].Packet, tests, problems);
            manager.KillAll();
        }
        catch (Exception exception)
        {
            problems.Add(Describe(exception));
        }

        Console.Out.Flush();
        Console.WriteLine();
        Console.WriteLine(ResultPrefix + JsonSerializer.Serialize(new Result(tests, problems)));
        Console.Out.Flush();

        // Not a normal return: a thread the module started would keep the process alive.
        Environment.Exit(0);
    }

    /// <summary>Finds the result in the output of a trial process. Null when it never got that far.</summary>
    public static (IReadOnlyList<ModuleTestResult> Tests, IReadOnlyList<string> Problems)? ReadResult(string output)
    {
        var line = output.Split('\n').LastOrDefault(text => text.StartsWith(ResultPrefix, StringComparison.Ordinal));
        var result = line is null ? null : JsonSerializer.Deserialize<Result>(line[ResultPrefix.Length..]);
        return result is null ? null : (result.Tests, result.Problems);
    }

    private static void Run(InstanceManager manager, ModulePacket packet, List<ModuleTestResult> tests,
        List<string> problems)
    {
        var name = manager.Candidate;
        var module = manager.Loader.Find(name)
                     ?? throw new ModuleException($"{name} was not loaded. Is it disabled?");

        foreach (var registration in packet.Registrations
                     .Where(registration => registration.Implementation.Assembly == module.Assembly
                                            && !registration.Abstraction.ContainsGenericParameters))
        {
            try
            {
                packet.Resolve(registration.Abstraction);
            }
            catch (Exception exception)
            {
                problems.Add($"{registration.Implementation.FullName} could not be created: {Describe(exception)}");
            }
        }

        packet.GetInstances();

        var methods = module.Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, ContainsGenericParameters: false })
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Where(method => method.IsDefined(typeof(ModuleTestAttribute)));

        foreach (var method in methods)
        {
            tests.Add(new ModuleTestResult($"{method.DeclaringType!.Name}.{method.Name}", RunTest(packet, method)));
        }
    }

    private static string? RunTest(ModulePacket packet, MethodInfo method)
    {
        try
        {
            // A new object for every test, so that one test cannot disturb the next.
            var test = packet.Resolve(method.ReflectedType!);

            try
            {
                (method.Invoke(test, null) as Task)?.GetAwaiter().GetResult();
                return null;
            }
            finally
            {
                (test as IDisposable)?.Dispose();
            }
        }
        catch (Exception exception)
        {
            return Describe(exception);
        }
    }

    private static string Describe(Exception exception)
    {
        var inner = exception is TargetInvocationException { InnerException: { } cause } ? cause : exception;
        return inner is ModuleException or ModuleCheckException
            ? inner.Message
            : $"{inner.GetType().Name}: {inner.Message}";
    }

    private sealed record Result(IReadOnlyList<ModuleTestResult> Tests, IReadOnlyList<string> Problems);

    private sealed class TrialRuntime : IRuntime
    {
        public int Id
        {
            get;
            private set;
        }

        public StartupManifest StartupManifest
        {
            get;
            private set;
        }

        public ModuleManifest ModuleManifest
        {
            get;
            private set;
        } = null!;

        public ModulePacket Packet
        {
            get;
            private set;
        } = null!;

        public InstanceManager Parent
        {
            get;
            private set;
        } = null!;

        public void Create(int id, StartupManifest startupManifest, ModuleManifest moduleManifest, ModulePacket packet,
            InstanceManager parent)
        {
            Id = id;
            StartupManifest = startupManifest;
            ModuleManifest = moduleManifest;
            Packet = packet;
            Parent = parent;
        }

        public void Start()
        {
        }

        public void Kill()
        {
        }
    }
}
