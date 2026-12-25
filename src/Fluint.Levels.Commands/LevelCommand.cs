//
// LevelCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

/// <summary>
///     What the level commands share: the level they work on, the caller's session in it, and how answers and
///     errors look.
/// </summary>
/// <remarks>
///     The modules a command needs are optional constructor parameters, because all commands are built in one go
///     and one that cannot be built would take the others down. A missing one is reported when it is needed.
/// </remarks>
/// <param name="workspace">The open levels. Registered by the host, so it outlives every module.</param>
/// <param name="prefabs">For commands that look at what is in copies: it is up to date then, also after a Git checkout.</param>
/// <param name="dispatcher">For commands on the thread of their caller. They wait there for what still grows, and <see cref="Execute" /> is on the main thread again unless <see cref="IsSlow" /> says otherwise.</param>
public abstract class LevelCommand<TArguments>(LevelWorkspace? workspace, IPrefabs? prefabs = null, IMainThreadDispatcher? dispatcher = null) : Command<TArguments> where TArguments : class
{
    // Most things are grown by then, and whoever asks for a picture of a tree does not want half of one.
    // Not longer, because this can be the main thread of a window.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    // About a picture of a window.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(15);

    /// <summary>
    ///     True for a command on the thread of its caller that takes long: <see cref="Execute" /> stays on that thread, and takes what it needs from
    ///     the level with <see cref="OnMain" />, best a <see cref="LevelDocument.CopyToRead" />.
    /// </summary>
    protected virtual bool IsSlow => false;

    protected LevelWorkspace Workspace => Need(workspace);

    protected LevelDocument Level
    {
        get
        {
            var level = Workspace.Current ?? throw new LevelEditException("no_level", "No level is open.", "Use level-new or level-open first.");
            prefabs?.Update(level);
            if (Context.Caller.Kind == CommandCallerKind.Agent)
            {
                SessionIn(level); // Whoever only reads is here too.
            }

            return level;
        }
    }

    /// <summary>The caller's own session: their grid, selection and undo history. Nobody can undo somebody else's work.</summary>
    protected LevelSession Session => SessionIn(Level);

    public sealed override CommandResult Run(TArguments arguments)
    {
        try
        {
            if (dispatcher is { IsBound: true, IsMainThread: false })
            {
                WaitForGrowth(dispatcher);
                return IsSlow ? Execute(arguments) : OnMain(() => Execute(arguments));
            }

            if (workspace?.Current is { } level)
            {
                prefabs?.Update(level, Patience);
            }

            return Execute(arguments);
        }
        catch (LevelEditException exception)
        {
            return Failed(LevelError.From(exception));
        }
    }

    // The window goes on meanwhile, and takes over what has grown.
    private void WaitForGrowth(IMainThreadDispatcher main)
    {
        if (prefabs == null)
        {
            return;
        }

        var clock = Stopwatch.StartNew();
        while (main.Invoke(IsGrowing) && clock.Elapsed < Patience)
        {
            Context.Cancellation.WaitHandle.WaitOne(Look);
            Context.Cancellation.ThrowIfCancellationRequested();
        }

        bool IsGrowing()
        {
            if (workspace?.Current is not { } level)
            {
                return false;
            }

            prefabs.Update(level);
            // Something may live in the prefabs too.
            return level.Growths.Unfinished.Count > 0 || level.Prefabs.Contents.Values.Any(content => content.Source?.Growths.Unfinished.Count > 0);
        }
    }

    protected abstract CommandResult Execute(TArguments arguments);

    protected LevelSession SessionIn(LevelDocument level)
    {
        var session = Workspace.SessionFor(level, Context.Caller);
        session.Work.See();
        return session;
    }

    /// <summary>Moves an agent's pointer to what it is looking at, so that the person can follow. A person has a mouse for that.</summary>
    protected void PointAt(IEnumerable<Entity> objects)
    {
        if (Context.Caller.Kind == CommandCallerKind.Agent
            && objects.Select(Level.BoundsOf).Aggregate((LevelBounds?)null, LevelBounds.Union) is { } box)
        {
            Session.Work.PointAt(box.Center);
        }
    }

    /// <summary>
    ///     For a command that needs the images and scripts of the level and runs on the caller's thread: waits for them here, so that the
    ///     window goes on meanwhile, and does the rest on the main thread.
    /// </summary>
    protected CommandResult WithImages(IMaterialImages? images, Func<CommandResult> execute, IMaterialScripts? scripts = null)
    {
        LoadImages(images, scripts);
        return OnMain(execute);
    }

    /// <summary>Waits on the thread of the caller until the images and scripts of the level are there. Does nothing on the main thread, which must not wait.</summary>
    protected void LoadImages(IMaterialImages? images, IMaterialScripts? scripts)
    {
        if (dispatcher is { IsMainThread: false } && (images != null || scripts != null))
        {
            foreach (var name in dispatcher.Invoke(() => MaterialFiles.NamesIn(Level)))
            {
                images?.Load(name);
                scripts?.Load(name);
            }
        }
    }

    /// <summary>Runs something on the main thread that needs to know who is calling. Here when there is no such thread.</summary>
    protected T OnMain<T>(Func<T> function)
    {
        return Context.OnMain(dispatcher, function);
    }

    protected static T Need<T>(T? module) where T : class
    {
        return module ?? throw new LevelEditException("not_loaded", $"This needs {typeof(T).Name}, which no loaded module provides.");
    }

    /// <summary>Where a file of the project is on this computer, for a person or an agent who wants to open it.</summary>
    protected string FullPath(string path)
    {
        return Path.GetFullPath(path, Workspace.ProjectFolder);
    }

    /// <exception cref="LevelEditException">The file exists and may not be replaced.</exception>
    protected static void CheckFree(IVirtualFileSystem project, string path, bool overwrite)
    {
        if (project.Find(path) != null && !overwrite)
        {
            throw new LevelEditException("file_exists", $"{path} already exists.", "Use another name, or set overwrite to replace it.");
        }
    }

    /// <exception cref="LevelEditException">The path has another ending.</exception>
    protected static string WithEnding(string path, string ending, string example)
    {
        return path.EndsWith(ending, StringComparison.OrdinalIgnoreCase)
            ? path
            : throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {ending}.", $"Give one like \"{example}\".");
    }

    protected static CommandResult Answer(object data, string message, CommandImage? image = null)
    {
        return new CommandResult(CommandStatus.Success, ToData(data), message) { Image = image };
    }

    /// <summary>
    ///     The text of an answer. A person on the console sees only this. An agent reads the data as well, so it gets
    ///     a headline instead of the same thing twice.
    /// </summary>
    protected string TextFor(string headline, Func<string> everything)
    {
        return Context.Caller.Kind == CommandCallerKind.Agent ? headline : everything();
    }

    protected static CommandResult Failed(LevelError error, object? data = null, string prefix = "")
    {
        var message = error.Hint == null ? error.Message : $"{error.Message} {error.Hint}";
        return new CommandResult(CommandStatus.Failure, ToData(data ?? new { error }), prefix + message);
    }

    // The levels have their own way of writing vectors, ids and names as JSON. As a finished JSON value it reaches
    // every caller that way, whatever serializer they use.
    private static JsonElement ToData(object data)
    {
        return JsonDocument.Parse(LevelJson.Serialize(data)).RootElement;
    }

    /// <summary>Three numbers as a vector, or null when none were given.</summary>
    protected static Vector3? Vector(string name, float[]? numbers)
    {
        return numbers switch
        {
            null or [] => null,
            [var x, var y, var z] => new Vector3(x, y, z),
            _ => throw new LevelEditException("invalid_vector", $"{name} has {numbers.Length} numbers.",
                "Give three: x (east), y (up), z (south), in metres.")
        };
    }

    protected static Vector3 RequiredVector(string name, float[] numbers)
    {
        return Vector(name, numbers) ?? throw new LevelEditException("invalid_vector", $"{name} is empty.",
            "Give three numbers: x (east), y (up), z (south), in metres.");
    }
}
