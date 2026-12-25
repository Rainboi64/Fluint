//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fluint.Browser.Facts;

/// <summary>What works in a page and how fast. Each line is one fact.</summary>
internal static class Program
{
    private static async Task Main()
    {
        Console.WriteLine($"FACT runtime: {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}, {Environment.ProcessorCount} processors, "
                          + $"{(typeof(object).Assembly.GetType("Mono.RuntimeStructs") != null ? "Mono" : "CoreCLR")}, compiles while running: {RuntimeFeature.IsDynamicCodeCompiled}, "
                          + $"Vector128: {Vector128.IsHardwareAccelerated}, Vector256: {Vector256.IsHardwareAccelerated}, Vector<float>: {System.Numerics.Vector<float>.Count}");

        // First alone, so that a wait that never ends is seen as the last line.
        await TryAsync("Task.Run and await", async () => await Task.Run(() => 1).WaitAsync(TimeSpan.FromSeconds(5)));
        await TryAsync("a timer", async () => await Task.Delay(20));
        Try("new Thread", () =>
        {
            var ran = false;
            var thread = new Thread(() => ran = true);
            thread.Start();
            return thread.Join(2000) && ran ? "ran" : "did not run";
        });
        Try("Parallel.For", () =>
        {
            var sum = 0;
            Parallel.For(0, 100, i => Interlocked.Add(ref sum, i));
            return sum;
        });
        Try("Parallel.For with two workers", () =>
        {
            var sum = 0;
            Parallel.For(0, 100, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => Interlocked.Add(ref sum, i));
            return sum;
        });
        Try("Task.Wait for a finished task", () =>
        {
            Task.CompletedTask.Wait();
            return "ok";
        });
        Try("Task.Wait for a running task", () => Task.Run(() => 1).Wait(1000) ? "ok" : "did not finish");
        Try("Monitor.Wait with a limit", () =>
        {
            var gate = new object();
            lock (gate)
            {
                return Monitor.Wait(gate, 5);
            }
        });
        Try("SemaphoreSlim.Wait with a limit", () => new SemaphoreSlim(0).Wait(5));
        Try("SemaphoreSlim.Wait(0)", () => new SemaphoreSlim(0).Wait(0));
        Try("Thread.Sleep", () =>
        {
            Thread.Sleep(5);
            return "ok";
        });

        var built = Try("Roslyn: the first module", () => Compile("One"));
        for (var i = 0; i < 4; i++)
        {
            built = Try("Roslyn: another", () => Compile("One")) ?? built;
        }

        if (built != null)
        {
            var room = Try("a module from bytes", () => Load(built));
            GC.Collect();
            for (var i = 0; i < 20 && room is { IsAlive: true }; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(10);
            }

            Console.WriteLine($"FACT unloading: {(room is { IsAlive: true } ? "the module is still in memory" : "the module is gone")}");
        }

        foreach (var (bodies, steps) in new[] { (100, 60), (1000, 30) })
        {
            Try($"BepuPhysics, {bodies} boxes", () => Pile.Run(bodies, steps));
        }

#if CIMGUI
        Try("Dear ImGui", Panels.Draw);
#endif
        Console.WriteLine("FACT the end");
    }

    // Not inlined, so that nothing here keeps the module alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Load(byte[] module)
    {
        var context = new AssemblyLoadContext("one", true);
        var answer = context.LoadFromStream(new MemoryStream(module)).GetType("One")!.GetMethod("Answer")!.Invoke(null, null);
        Console.WriteLine($"FACT the module answers {answer}");
        context.Unload();
        return new WeakReference(context);
    }

    private static byte[] Compile(string name)
    {
        const string code =
            """
            using System.Collections.Generic;
            using System.Linq;

            public static class One
            {
                private record Thing(string Name, int Size);

                public static int Answer()
                {
                    var things = new List<Thing> { new("a", 40), new("b", 2) };
                    return things.Sum(thing => thing.Size);
                }
            }
            """;
        var references = Directory.Exists("/refs") ? Directory.GetFiles("/refs") : ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal)).ToArray();
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code)], references.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, concurrentBuild: false));
        using var result = new MemoryStream();
        var emitted = compilation.Emit(result);
        return emitted.Success ? result.ToArray() : throw new InvalidOperationException(string.Join("; ", emitted.Diagnostics.Take(3)));
    }

    private static T? Try<T>(string what, Func<T> work)
    {
        var began = Stopwatch.GetTimestamp();
        try
        {
            var result = work();
            Console.WriteLine($"FACT {what}: {(result switch { byte[] bytes => $"{bytes.Length} bytes", WeakReference => "ran", _ => result })} in {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0.0} ms");
            return result;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"FACT {what}: {(exception.InnerException ?? exception).GetType().Name}: {(exception.InnerException ?? exception).Message}");
            return default;
        }
    }

    private static async Task TryAsync(string what, Func<Task> work)
    {
        var began = Stopwatch.GetTimestamp();
        try
        {
            await work();
            Console.WriteLine($"FACT {what}: ok in {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0.0} ms");
        }
        catch (Exception exception)
        {
            Console.WriteLine($"FACT {what}: {exception.GetType().Name}: {exception.Message}");
        }
    }
}
