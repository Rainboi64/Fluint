//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Runtime;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Storage;
using Xunit;

namespace Fluint.Chat.Tests;

/// <summary>What the fake agents do. A test sets it before it sends a message.</summary>
public sealed class Script
{
    public Func<IAnswer, CancellationToken, Task> Answer
    {
        get;
        set;
    } = (answer, _) =>
    {
        answer.Write("Hello.");
        return Task.CompletedTask;
    };

    public ConcurrentQueue<IAnswer> Answers
    {
        get;
    } = [];
}

public sealed class FakeAgent(Script script) : IChatAgent
{
    public string Name => "Fake";

    public IReadOnlyList<string> Models => ["small", "large"];

    public Task Answer(IAnswer answer, CancellationToken stop)
    {
        script.Answers.Enqueue(answer);
        return script.Answer(answer, stop);
    }
}

public sealed class OtherAgent : IChatAgent
{
    public string Name => "Other";

    public async Task Answer(IAnswer answer, CancellationToken stop)
    {
        answer.Write("I am the other one.");
        await Task.Yield();
    }
}

/// <summary>A whole program with a project folder of its own, with or without a main thread.</summary>
internal sealed class Program : IDisposable
{
    private static readonly Lazy<ModuleManifest> Manifest = new(() => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")));

    private readonly Thread? _main;
    private readonly Action<ModuleCollection>? _services;
    private readonly bool _ownsFolder;
    private volatile bool _isClosing;
    private bool _isDisposed;

    public Program(bool hasWindow = true, string? folder = null, Action<ModuleCollection>? services = null)
    {
        _ownsFolder = folder == null;
        Folder = folder ?? Directory.CreateTempSubdirectory("fluint-chat-").FullName;
        Workspace = new LevelWorkspace(Folder);
        Workspace.Map.User = "Ann";
        _services = services;
        Packet = Restart();

        var level = new LevelDocument();
        Workspace.Documents.Add(level);
        Workspace.Current = level;
        if (!hasWindow)
        {
            return;
        }

        using var ready = new ManualResetEventSlim();
        _main = new Thread(() =>
        {
            using var pump = Dispatcher.BindToCurrentThread();
            ready.Set();
            while (!_isClosing)
            {
                pump.RunPending();
                Thread.Sleep(2);
            }

            // Like the window: the modules go first, on the main thread, and then its queue.
            Packet.Dispose();
        }) { IsBackground = true };
        _main.Start();
        ready.Wait();
    }

    public string Folder { get; }

    public Script Script { get; } = new();

    public LevelWorkspace Workspace { get; }

    public ModulePacket Packet { get; }

    public ChatWorld World => Workspace.Chats;

    public LevelDocument Level => Workspace.Current!;

    public IChats Chats => Packet.GetSingleton<IChats>();

    public ILevelEditor Editor => Packet.GetSingleton<ILevelEditor>();

    public IVirtualFileSystem Files => Packet.GetSingleton<IVirtualFileSystem>();

    public ICommandGateway Gateway => Packet.GetSingleton<ICommandGateway>();

    public LevelSession Person => Workspace.Map.SessionIn(Level);

    public IMainThreadDispatcher Dispatcher => Packet.GetSingleton<IMainThreadDispatcher>();

    /// <summary>New objects of all modules, for the same workspace.</summary>
    public ModulePacket Restart()
    {
        return ModulesManager.LoadManifest(Manifest.Value, configure: collection =>
        {
            collection.AddInstance<ILevelFileStore>(new LevelFileStore());
            collection.AddInstance(Workspace);
            collection.AddInstance(Script);
            collection.AddModule(typeof(FakeAgent));
            collection.AddModule(typeof(OtherAgent));
            _services?.Invoke(collection);
        }).GenerateModulePacket(null);
    }

    /// <summary>Ends the program in an orderly way and leaves the folder.</summary>
    public void Close()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _isClosing = true;
        if (_main != null)
        {
            _main.Join();
        }
        else
        {
            Packet.Dispose();
        }
    }

    public void Dispose()
    {
        Close();
        if (_ownsFolder)
        {
            Directory.Delete(Folder, true);
        }
    }

    /// <summary>On the main thread, with the gate.</summary>
    public T Do<T>(Func<T> function)
    {
        return Dispatcher.Invoke(() =>
        {
            lock (World.Gate)
            {
                return function();
            }
        });
    }

    public StableId Send(string text, StableId? chat = null, params StableId[] attached)
    {
        return Do(() => Chats.Send(chat ?? Chats.Start("Fake"), text, attached));
    }

    public StableId ChatOf(StableId message)
    {
        return Do(() => World.Get<ChildOf>(message)!.Value.Parent);
    }

    public string Text(StableId message)
    {
        return Do(() => World.Get<Message>(message)?.Text ?? "");
    }

    public string? Failure(StableId id)
    {
        return Do(() => World.Get<Failed>(id)?.Reason);
    }

    public List<T> Below<T>(StableId message) where T : struct
    {
        return Do(() => World.ChildrenOf(message).Select(id => World.Get<T>(id)).OfType<T>().ToList());
    }

    /// <summary>Sends a message and waits for the whole answer.</summary>
    public async Task<StableId> Ask(string text, Func<IAnswer, CancellationToken, Task>? script = null, StableId? chat = null)
    {
        Script.Answer = script ?? Script.Answer;
        var answer = Send(text, chat);
        await Finished(answer);
        return answer;
    }

    public Task Finished(StableId answer)
    {
        return Until(() => Do(() => !World.Has<Answering>(answer)));
    }

    public EditResult Edit(string json)
    {
        var result = Do(() => Editor.ExecuteJson(Person, json));
        Assert.True(result.Ok, result.Error?.Message);
        return result;
    }

    public List<string> Names()
    {
        return Do(() => Level.Objects().Select(Level.NameOf).Order().ToList());
    }

    public CommandResult Command(string name, object? arguments = null, CommandCaller? caller = null)
    {
        return Gateway.Invoke(caller ?? CommandCaller.Console, name, JsonSerializer.SerializeToElement(arguments ?? new { }));
    }

    /// <summary>The chats that are written. While one is being written there is another file beside them, which gets its name at the end.</summary>
    public string[] ChatFiles()
    {
        var folder = Path.Combine(Folder, "chats");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.chat") : [];
    }

    public async Task<string> Saved()
    {
        await Until(() => ChatFiles().Length > 0);
        return Encoding.UTF8.GetString(await File.ReadAllBytesAsync(ChatFiles()[0]));
    }

    public static Task Until(Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string what = "")
    {
        return Patient.UntilAsync(condition, what: what);
    }
}
