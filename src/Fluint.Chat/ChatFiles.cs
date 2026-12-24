//
// ChatFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Chat;

/// <summary>Keeps the chats of the world and the files in <c>chats/</c> the same.</summary>
/// <remarks>
///     Files are written on another thread, one after the other, because a disk can take longer than a frame. Everything else
///     here is called while the gate of the world is held. It is Fluint that writes, never the agent whose command may be running
///     at that moment: agents may not change these files. So nothing of a command flows into the writing.
/// </remarks>
internal sealed class ChatFiles(LevelWorkspace workspace, IVirtualFileSystem files, IMainThreadDispatcher dispatcher) : IDisposable
{
    public const string Folder = "chats", Extension = ".chat";

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    // Chats whose newest state is not written yet, and how many writes of a chat are on their way.
    private readonly HashSet<StableId> _changed = [];
    private readonly Dictionary<StableId, int> _onTheWay = [];
    private readonly Lock _order = new();
    private bool _isDisposed;
    private long? _seen;
    private Timer? _timer;
    private Task _writing = Task.CompletedTask;

    private ChatWorld World => workspace.Chats;

    /// <summary>Reads what is new or was changed by somebody else, for example by Git.</summary>
    /// <param name="isBusy">Chats that are being answered: what is in memory is newer than any file.</param>
    public void Refresh(Func<StableId, bool> isBusy)
    {
        var revision = files.Revision;
        if (_seen == revision)
        {
            return;
        }

        _seen = revision;
        var known = World.Agents().Select(id => (Id: id, File: World.Get<ChatFile>(id))).Where(chat => chat.File != null)
            .ToDictionary(chat => chat.File!.Value.Path, chat => (chat.Id, File: chat.File!.Value));
        foreach (var entry in files.List(Folder).Where(entry => !entry.IsFolder && entry.Path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)))
        {
            if (!known.Remove(entry.Path, out var chat))
            {
                Load(entry, null);
            }
            else if (_onTheWay.ContainsKey(chat.Id) || _changed.Contains(chat.Id) || isBusy(chat.Id))
            {
                _seen = null; // Look again when it is quiet.
            }
            else if (chat.File.Size != entry.Size || chat.File.Changed != entry.Changed)
            {
                Load(entry, chat.Id);
            }
        }

        foreach (var (id, _) in known.Values)
        {
            if (_onTheWay.ContainsKey(id) || _changed.Contains(id) || isBusy(id))
            {
                _seen = null;
            }
            else
            {
                Remove(id);
            }
        }
    }

    public void Forget()
    {
        _seen = null;
        _changed.Clear();
        foreach (var id in World.Agents())
        {
            Remove(id);
        }
    }

    /// <summary>Writes a chat within half a second. What changes until then goes along.</summary>
    public void SaveSoon(StableId chat)
    {
        _changed.Add(chat);
        if (!_isDisposed)
        {
            using var _ = ExecutionContext.SuppressFlow();
            _timer ??= new Timer(_ => dispatcher.Post(() =>
            {
                lock (World.Gate)
                {
                    SaveChanged();
                }
            }), null, Interval, Timeout.InfiniteTimeSpan);
        }
    }

    public void Save(StableId chat)
    {
        _changed.Remove(chat);
        if (!World.Has<Agent>(chat))
        {
            return;
        }

        var file = World.Get<ChatFile>(chat);
        var path = file?.Path ?? $"{Folder}/{NameFor(World.Get<Agent>(chat)!.Value.Title)}-{chat.Peer >> 48:x4}{chat.Sequence:x}{Extension}";
        if (file == null)
        {
            World.Set(chat, new ChatFile(path, 0, default));
        }

        var content = ChatText.Write(World, chat);
        var project = World.Project;
        _onTheWay[chat] = _onTheWay.GetValueOrDefault(chat) + 1;
        lock (_order)
        {
            using var _ = ExecutionContext.SuppressFlow();
            _writing = _writing.ContinueWith(_ => Write(chat, path, content, project), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    /// <summary>Writes everything that is left and waits for it.</summary>
    public void Dispose()
    {
        lock (World.Gate)
        {
            _isDisposed = true;
            SaveChanged();
        }

        Task writing;
        lock (_order)
        {
            writing = _writing;
        }

        writing.Wait(TimeSpan.FromSeconds(5));
    }

    private void SaveChanged()
    {
        _timer?.Dispose();
        _timer = null;
        foreach (var chat in _changed.ToList())
        {
            Save(chat);
        }
    }

    private void Write(StableId chat, string path, byte[] content, string? project)
    {
        FileEntry? entry = null;
        string? problem = null;
        try
        {
            // Somebody may have opened another project meanwhile. The chat does not belong there.
            if (workspace.ProjectFolder == project)
            {
                files.Write(path, content);
                entry = files.Find(path);
            }
        }
        catch (Exception exception)
        {
            problem = exception.Message;
        }

        // When the program ends nobody runs this any more, and nobody needs it.
        dispatcher.Post(() =>
        {
            lock (World.Gate)
            {
                if (_onTheWay[chat] == 1)
                {
                    _onTheWay.Remove(chat);
                }
                else
                {
                    _onTheWay[chat]--;
                }

                World.NotSaved = problem == null ? null : $"The chat could not be saved: {problem}";
                if (entry != null && World.Has<ChatFile>(chat))
                {
                    World.Set(chat, new ChatFile(path, entry.Size, entry.Changed));
                }
            }
        });
    }

    private void Load(FileEntry entry, StableId? existing)
    {
        // The undo steps are not in the file. Those of this run are still good.
        var steps = new Dictionary<StableId, LevelUndoStep>();
        if (existing is { } old)
        {
            foreach (var id in World.ChildrenOf(old).SelectMany(World.ChildrenOf))
            {
                if (World.Get<LevelChange>(id)?.Step is { } step)
                {
                    steps[id] = step;
                }
            }

            Remove(old);
        }

        var file = new ChatFile(entry.Path, entry.Size, entry.Changed);
        try
        {
            Add(ChatText.Read(entry.Path, files.Read(entry.Path)), file, steps);
        }
        catch (LevelEditException exception)
        {
            var chat = World.Add(World.Player(""), new Agent("", entry.Name));
            World.Set(chat, new Failed(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}"));
            World.Set(chat, file);
        }
    }

    private void Add(SavedChat saved, ChatFile file, Dictionary<StableId, LevelUndoStep> steps)
    {
        var ids = saved.Messages.SelectMany(message => message.Calls.Select(call => call.Id).Concat(message.Changes.Select(change => change.Id)).Append(message.Id));
        if (ids.Append(saved.Id).Any(id => World.Registry.TryGetEntity(id, out _)))
        {
            throw new LevelEditException("damaged_file", $"\"{file.Path}\" is a copy of another chat.", "Delete one of the two.");
        }

        var chat = World.Add(World.Player(saved.Player), new Agent(saved.Agent, saved.Title), saved.Id);
        World.Set(chat, new Model(saved.Model ?? ""));
        World.Set(chat, file);
        foreach (var message in saved.Messages)
        {
            var id = World.Add(chat, new Message(string.Join('\n', message.Lines)), message.Id);
            World.Set(id, message.Author);
            if (message.Attached is { } attached)
            {
                World.Set(id, new Attached(attached));
            }

            if (message.LookingAt is { } looking)
            {
                World.Set(id, looking);
            }

            foreach (var (callId, call) in message.Calls)
            {
                World.Add(id, call, callId);
            }

            foreach (var (changeId, change) in message.Changes)
            {
                World.Add(id, change with { Step = steps.GetValueOrDefault(changeId) }, changeId);
            }

            if (message.Cost is { } cost)
            {
                World.Set(id, new Cost(cost));
            }

            if (message.Author.IsAgent && (message.IsDone ? message.Failed : "Fluint was closed before the answer was finished.") is { } reason)
            {
                World.Set(id, new Failed(reason));
            }
        }
    }

    private void Remove(StableId id)
    {
        foreach (var child in World.ChildrenOf(id).ToList())
        {
            Remove(child);
        }

        if (World.Registry.TryGetEntity(id, out var entity))
        {
            World.Registry.Destroy(entity);
        }
    }

    // Plain letters only: the name has to work on every system, and in a link.
    private static string NameFor(string title)
    {
        var name = new StringBuilder();
        foreach (var letter in title.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(letter))
            {
                name.Append(letter);
            }
            else if (name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }

            if (name.Length == 40)
            {
                break;
            }
        }

        return name.ToString().Trim('-') is { Length: > 0 } text ? text : "chat";
    }
}
