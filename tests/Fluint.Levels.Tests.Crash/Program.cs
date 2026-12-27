//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Storage;
using Fluint.Storage;

namespace Fluint.Levels.Tests.Crash;

/// <summary>
///     Opens a level, puts one block after the other into it, and keeps what is not saved, as the editor does between two frames. Never ends by itself. Arguments: the folder for
///     what is kept, the project, the level, how many times faster the clock goes than a real one, how many blocks are built before it rests for good (0 for no rest).
/// </summary>
internal static class Program
{
    private static void Main(string[] args)
    {
        var (folder, project, path, speed, most) = (args[0], args[1], args[2], double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture), int.Parse(args[4]));
        using var files = new KeptFiles(folder);
        var workspace = new LevelWorkspace(project);
        using var modules = ModulesManager.LoadManifest(ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")), configure: services =>
        {
            services.AddInstance<ILevelFileStore>(new LevelFileStore());
            services.AddInstance(workspace);
            services.AddInstance<IKeptFiles>(files);
            services.AddInstance<TimeProvider>(new Fast(speed));
        }).GenerateModulePacket(null);

        var editor = modules.GetSingleton<ILevelEditor>();
        var kept = modules.GetSingleton<IKeptWork>();
        var level = modules.GetSingleton<ILevelDocuments>().Open(path);
        workspace.Documents.Add(level);
        workspace.Current = level;
        var session = level.OpenSession("somebody");
        Console.WriteLine("ready");
        for (var built = 0;;)
        {
            if (most == 0 || built < most)
            {
                var result = editor.ExecuteJson(session, $$"""{"op":"create_box","name":"built-{{built++}}","min":[0,{{built}},0],"max":[1,{{built + 1}},1]}""");
                if (!result.Ok)
                {
                    throw new InvalidOperationException(result.Error!.Message);
                }

                Console.WriteLine($"{built} {Stopwatch.GetTimestamp()}");
            }

            kept.Update();
            if (kept.Problem is { } problem)
            {
                Console.WriteLine($"problem {problem}");
            }

            Thread.Sleep(2);
        }
    }

    private sealed class Fast(double speed) : TimeProvider
    {
        public override long GetTimestamp()
        {
            return (long)(Stopwatch.GetTimestamp() * speed);
        }
    }
}
