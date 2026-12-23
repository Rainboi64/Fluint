// 
// Editor.c.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Editor.Layout;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;
using Fluint.Layer.Localization;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Runtime;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;
using Fluint.Storage;

namespace Fluint.Runtime;

public static class Editor
{
    private const string BaseFileLocation = "moduleManifest.json";
    private const string VersionDetails = "pre-α 2023.0.0.00";

    public static void Start()
    {
        var timeName = GetTimeOfDayName(DateTime.Now);
        var username = Environment.UserName;

        var moduleDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, BaseFileLocation);
        ConsoleHelper.WriteEmbeddedColorLine(
            $"Good {timeName} [blue]{username}[/blue] Welcome to [red]Fluint[/red] [magenta]{VersionDetails}[/magenta].");

        var manifest = new StartupManifest(Environment.GetCommandLineArgs(), moduleDirectory, VersionDetails);

        // The application database is opened by the host, before any module is loaded, and closed when this
        // method returns. The modules receive it through the container; they never open it themselves.
        using var storage = ApplicationDatabase.OpenOrRecover(null, aside => ConsoleHelper.WriteWarning(
            $"The state database was damaged and has been replaced by an empty one. The old file was kept as \"{aside}\"."));

        var manager = new InstanceManager(manifest, configureServices: services =>
        {
            storage.RegisterWith(services);
            LevelFileStore.RegisterWith(services, manifest.CommandLineArguments);
        });

        if (manifest.CommandLineArguments.Any(x => x.ToUpper() == "--SDK"))
        {
            // Console only. No window loop ever binds the main thread dispatcher, so every command runs
            // inline on this thread. The console loop does not return.
            var sdk = manager.CreateInstance<SdkInstance>();
            manager.Instances[sdk].Start();
            return;
        }

        var fluint = manager.CreateInstance<EditorInstance>();
        var packet = manager.Instances[fluint].Packet;

        manager.Instances[fluint].Start();

        var configurationManager = packet.GetSingleton<IConfigurationManager>();
        var uiConfiguration = configurationManager.Get<UIConfiguration>();

        packet.GetSingleton<ILocalizationManager>().ActiveLanguage = uiConfiguration.Language;

        var provider = packet.CreateScoped<IWindowProvider>();
        var window = packet.CreateScoped<IWindow>();
        
        provider.Adopt(window);
        {
            var layout = new MainWindowLayout(packet);
            layout.Initialize(window.UILayer);
        }

        // Started only now: creating the provider bound the dispatcher to this thread, so a command typed
        // before the first frame waits in the queue instead of running beside the startup code above.
        StartConsole(manifest, manager, fluint);

        // For the same reason, servers that let other programs run commands (the MCP server, when enabled)
        // start only now.
        CommandServers.StartAll(packet);

        try
        {
            provider.Start();
        }
        finally
        {
            // The window loop has ended. Give jobs the chance to stop what they started.
            packet.CreateScoped<IJobManager>().Invoke(JobSchedule.WindowDisposing, new JobArgs(window));
            manager.KillAll();
        }
    }

    // Creates an SDK attached to the fluint instance, reading commands on a thread of its own.
    private static void StartConsole(StartupManifest manifest, InstanceManager manager, int fluint)
    {
        var editor = manager.Instances[fluint];

        // LongRunning gives the console its own thread: it blocks on the keyboard for the whole session,
        // which would otherwise tie up a thread-pool thread meant for short work.
        var console = Task.Factory.StartNew(() =>
        {
            var sdk = new SdkInstance();
            sdk.Create(1, manifest, editor.ModuleManifest, editor.Packet, manager);
            sdk.Start();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        // A Task does not throw where it fails: it stores the exception until someone awaits it or reads
        // its Exception. Nobody awaits this one, so without this continuation a crash in the console would
        // go unnoticed and the prompt would just stop answering. A warning, not an error: the editor works
        // without a console, for example when it is started without a terminal.
        console.ContinueWith(
            task => editor.Packet.GetSingleton<ILogger>()
                .Warning(task.Exception!.GetBaseException(), "[{0}] The console stopped", "Fluint"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    private static string GetTimeOfDayName(DateTime time)
    {
        return time.TimeOfDay.TotalHours switch
        {
            < 12 => "morning",
            < 17 => "afternoon",
            > 17 => "evening",
            _ => "day"
        };
    }
}