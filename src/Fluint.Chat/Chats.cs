//
// Chats.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Modularity;
using Fluint.Layer.Secrets;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Chat;

/// <summary>Runs the answers. All state is in the <see cref="ChatWorld" />, except which answers run now.</summary>
/// <remarks>
///     <b>Two locks.</b> Without a main thread two answers could change a level at the same time, so everything that touches
///     levels holds <see cref="_levels" />, and everything that touches the world its gate. Whoever needs both takes
///     <see cref="_levels" /> first.
/// </remarks>
public sealed class Chats : IChats, IModuleUser, IDisposable
{
    private const string Stopped = ChatWorld.Stopped;
    private const int MostObjects = 200;

    /// <summary>How long an agent may go on after Stop.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    // Answers that are over although their module still runs. Their DLL cannot be replaced yet.
    private readonly List<(IChatAgent Module, Task Work)> _abandoned = [];
    private readonly IMainThreadDispatcher _dispatcher;
    private readonly ILevelEditor? _editor;
    private readonly ChatFiles _files;
    private readonly ICommandGateway _gateway;
    private readonly IInputScript? _inputScript;
    private readonly HashSet<IModule> _leaving = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _levels = new();
    private readonly ModulePacket _packet;
    private readonly Dictionary<RunningAnswer, IChatAgent> _running = [];
    private readonly ISecrets? _secrets;
    private readonly LevelWorkspace _workspace;
    private bool _isDisposed;
    private (string Name, long LookedAt, bool Has) _key = ("", 0, false);

    public Chats(LevelWorkspace workspace, IVirtualFileSystem files, ICommandGateway gateway, IMainThreadDispatcher dispatcher,
        ModulePacket packet, ILevelEditor? editor = null, IInputScript? inputScript = null, ISecrets? secrets = null)
    {
        _workspace = workspace;
        _gateway = gateway;
        _dispatcher = dispatcher;
        _packet = packet;
        _editor = editor;
        _inputScript = inputScript;
        _secrets = secrets;
        _files = new ChatFiles(workspace, files, dispatcher);
    }

    public IReadOnlyList<string> Agents => [.. Modules().Select(module => module.Name).Distinct()];

    private ChatWorld World => _workspace.Chats;

    public IReadOnlyList<string> ModelsOf(string agent)
    {
        return Find(agent)?.Models ?? [];
    }

    public ChatKey? KeyOf(string agent)
    {
        return Find(agent)?.Key;
    }

    public ChatAgentState? StateOf(string agent)
    {
        return Find(agent)?.State;
    }

    public string AgentFor(string? wanted)
    {
        var module = (wanted == null ? null : Find(wanted)) ?? Modules().FirstOrDefault();
        return module is { Key: { } key } && Modules().FirstOrDefault(other => other is { Key: null, State.IsReady: true }) is { } waiting && !HasKey(key)
            ? waiting.Name
            : module?.Name ?? "";
    }

    public void Refresh()
    {
        lock (World.Gate)
        {
            if (World.Project != _workspace.ProjectFolder)
            {
                foreach (var answer in _running.Keys.ToList())
                {
                    answer.Stop("Another project was opened.");
                    Finish(answer, null);
                }

                _files.Forget();
                World.Project = _workspace.ProjectFolder;
            }

            _files.Refresh(chat => _running.Keys.Any(answer => answer.Chat == chat));
        }
    }

    public StableId Start(string? agent = null, string? model = null)
    {
        RequirePerson("start a chat");
        Refresh();
        lock (World.Gate)
        {
            var newest = World.Agents().Where(IsMine).OrderByDescending(chat => World.Get<ChatFile>(chat)?.Changed ?? DateTime.MaxValue)
                .Select(chat => World.Get<Agent>(chat)!.Value.Name).FirstOrDefault(name => Find(name) != null);
            var module = Require(agent ?? (AgentFor(newest) is { Length: > 0 } usual ? usual : null));
            var chat = World.Add(World.Player(_workspace.Map.User), new Agent(module.Name, ""));
            World.Set(chat, new Model(ModelFor(module, model)));
            return chat;
        }
    }

    public void Choose(StableId chat, string agent, string? model = null)
    {
        RequirePerson("choose who answers");
        lock (World.Gate)
        {
            RequireMine(chat);
            var module = Require(agent);
            World.Set(chat, World.Get<Agent>(chat)!.Value with { Name = module.Name });
            World.Set(chat, new Model(ModelFor(module, model)));
            if (World.Has<ChatFile>(chat))
            {
                _files.SaveSoon(chat);
            }
        }
    }

    public StableId Send(StableId chat, string text, params IReadOnlyList<StableId> attached)
    {
        RequirePerson("send a message");
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new LevelEditException("no_text", "The message is empty.");
        }

        if (Hide(text) != text)
        {
            throw new LevelEditException("secret_in_text", "This message has a key in it, and chats are saved in the project. Nothing was sent.", "Take it out.");
        }

        Refresh();
        lock (World.Gate)
        {
            RequireMine(chat);
            if (!World.AnswerOf(chat).IsNone)
            {
                throw new LevelEditException("still_answering", "The last message is still being answered.", "Wait for it, or stop it.");
            }

            var agent = World.Get<Agent>(chat)!.Value;
            var module = Require(Find(agent.Name) == null ? agent.Name : AgentFor(agent.Name));
            if (module.Name != agent.Name)
            {
                agent = agent with { Name = module.Name };
                World.Set(chat, agent);
                World.Set(chat, new Model(ModelFor(module, null)));
            }

            text = text.Trim();
            if (agent.Title.Length == 0)
            {
                World.Set(chat, agent with { Title = TitleFor(text) });
            }

            var before = Before(chat);
            var question = World.Add(chat, new Message(text));
            World.Set(question, new Author(_workspace.Map.User, false));
            if (attached.Count > 0)
            {
                World.Set(question, new Attached([.. attached]));
            }

            var looking = LookingAt.Now(_workspace);
            if (looking is { } seen)
            {
                World.Set(question, seen);
            }

            var id = World.Add(chat, new Message(""));
            World.Set(id, new Author(module.Name, true));
            World.Set(id, new Answering());
            World.Remove<StopRequested>(chat);
            _files.Save(chat);

            var answer = new RunningAnswer(this, chat, id, CommandCaller.Agent(module.Name, chat.ToString()), text, [.. attached], looking, before,
                World.Get<Model>(chat)?.Name ?? "");
            Begin(answer, module);
            return id;
        }
    }

    public void Stop(StableId chat)
    {
        RequirePerson("stop an answer");
        lock (World.Gate)
        {
            if (!World.AnswerOf(chat).IsNone)
            {
                World.Set(chat, new StopRequested());
            }
        }
    }

    public IReadOnlyList<string> Undo(StableId id)
    {
        RequirePerson("take back what an answer changed");
        lock (_levels)
        lock (World.Gate)
        {
            var isChange = World.Has<LevelChange>(id);
            var message = isChange ? World.Get<ChildOf>(id)!.Value.Parent : id;
            if (World.Has<Answering>(message))
            {
                throw new LevelEditException("still_answering", "This answer is still being written.", "Stop it first.");
            }

            var changes = (isChange ? [id] : World.ChildrenOf(message)).Where(child => World.Get<LevelChange>(child) is { IsUndone: false }).Reverse().ToList();
            if (changes.Count == 0)
            {
                throw new LevelEditException("nothing_to_undo", "There is nothing to take back.");
            }

            var notes = new List<string>();
            var done = 0;
            LevelEditException? problem = null;
            foreach (var change in changes)
            {
                try
                {
                    notes.AddRange(TakeBack(change));
                    done++;
                }
                catch (LevelEditException exception)
                {
                    problem ??= exception;
                    notes.Add(exception.Message);
                }
            }

            // Not when a part of it worked: then the person has to hear about both.
            if (done == 0 && problem != null)
            {
                throw problem;
            }

            _files.SaveSoon(World.Get<ChildOf>(message)!.Value.Parent);
            return [.. notes.Distinct()];
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What a running answer asks for, from its own thread
    // ---------------------------------------------------------------------------------------------------------

    internal IReadOnlyList<GatewayCommand> CommandsFor(RunningAnswer answer)
    {
        return _gateway.List(answer.Caller);
    }

    internal void Post(Action action)
    {
        _dispatcher.Post(() =>
        {
            lock (World.Gate)
            {
                action();
            }
        });
    }

    /// <summary>Brings the text and the cost into the world.</summary>
    internal void Update(RunningAnswer answer)
    {
        if (!answer.IsOver)
        {
            Copy(answer);
            FollowWriting(answer);
            _files.SaveSoon(answer.Chat);
        }
    }

    internal async Task<string> RunAsync(RunningAnswer answer, string command, string input)
    {
        var arguments = default(JsonElement);
        string? mistake = null;
        try
        {
            using var json = JsonDocument.Parse(input.Length == 0 ? "{}" : input);
            arguments = json.RootElement.Clone();
        }
        catch (JsonException exception)
        {
            mistake = $"The input is not JSON: {exception.Message}";
        }

        var descriptor = _gateway.List(answer.Caller).FirstOrDefault(offered => offered.Descriptor.Name == command)?.Descriptor;
        return TextOf(await NoteAsync(answer, answer.Caller, command, input, mistake == null && descriptor != null ? descriptor.Thread : CommandThread.Main,
            () => mistake != null ? CommandResult.Error(mistake) : _gateway.Invoke(answer.Caller, command, arguments, answer.Stopping)).ConfigureAwait(false));
    }

    /// <summary>Runs a command and notes with the answer that it ran and what it changed.</summary>
    /// <param name="answer">For which answer.</param>
    /// <param name="caller">In whose name it changes levels.</param>
    /// <param name="command">Its name.</param>
    /// <param name="input">The arguments as JSON.</param>
    /// <param name="thread">Where it runs.</param>
    /// <param name="run">Runs it.</param>
    internal async Task<CommandResult> NoteAsync(RunningAnswer answer, CommandCaller caller, string command, string input, CommandThread thread, Func<CommandResult> run)
    {
        var stop = answer.Stopping;
        var (call, before, written) = await OnMain(() => BeginCall(answer, caller, new ToolCall(Hide(command), Hide(input), "", ToolCallState.Running))).WaitAsync(stop).ConfigureAwait(false);
        if (thread == CommandThread.Caller)
        {
            // It may wait for the main thread, or for the person: nobody else has to wait with it. When the answer is stopped
            // it goes on, and what it changed is still noted.
            var work = Task.Run(async () =>
            {
                var outcome = run();
                await OnMain(() => EndCall(answer, caller, call, before, outcome, written)).ConfigureAwait(false);
                return outcome;
            }, CancellationToken.None);
            return await work.WaitAsync(stop).ConfigureAwait(false);
        }

        // In one piece, so that everything that is new afterwards was done by this command.
        return await OnMain(() =>
        {
            RequireRunning(answer);
            var steps = Steps(caller, true);
            var outcome = run();
            EndCall(answer, caller, call, steps, outcome, written);
            return outcome;
        }).WaitAsync(stop).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Module swaps and the end
    // ---------------------------------------------------------------------------------------------------------

    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        _leaving.UnionWith(leaving);
        var pause = new SwapPause(this);
        try
        {
            StopAnswers(answer => _leaving.Contains(_running[answer]),
                answer => $"{answer.Caller.Name} was replaced while it answered. Send the message again.", patience);
            _abandoned.RemoveAll(answer => answer.Work.IsCompleted);
            if (_abandoned.Find(answer => _leaving.Contains(answer.Module)).Module is { } busy)
            {
                throw new ModuleException($"{busy.Name} is still working on an answer that was stopped. Try again when it is done.");
            }

            return pause;
        }
        catch
        {
            pause.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        StopAnswers(_ => true, _ => "Fluint was closed before the answer was finished.", Patience);
        _files.Dispose();
    }

    private void StopAnswers(Func<RunningAnswer, bool> which, Func<RunningAnswer, string> reason, TimeSpan patience)
    {
        List<RunningAnswer> answers;
        lock (World.Gate)
        {
            answers = _running.Keys.Where(which).ToList();
            answers.ForEach(answer => answer.Stop(reason(answer)));
        }

        // Only the modules: what follows them needs this thread.
        Task.WhenAll(answers.Select(answer => answer.Work)).Wait(patience);
        lock (World.Gate)
        {
            answers.ForEach(answer => Finish(answer, null));
        }
    }

    private sealed class SwapPause(Chats owner) : IDisposable
    {
        public void Dispose()
        {
            owner._leaving.Clear();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The life of an answer. All of this holds the gate.
    // ---------------------------------------------------------------------------------------------------------

    private void Begin(RunningAnswer answer, IChatAgent module)
    {
        if (_running.Count == 0)
        {
            World.Registry.ChangeEmitted += Watch;
        }

        _running.Add(answer, module);

        // Whoever sends a message may be inside a command of the console. The answer is not part of that command.
        using (ExecutionContext.SuppressFlow())
        {
            answer.Work = Task.Run(() => WorkAsync(module, answer));
            _ = answer.Work.ContinueWith(work => Post(() => Finish(answer, work.Result)), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    // Only text comes out of here. An exception would keep the DLL of the module in memory.
    private static async Task<string?> WorkAsync(IChatAgent module, RunningAnswer answer)
    {
        try
        {
            await module.Answer(answer, answer.Stopping).ConfigureAwait(false);
            return null;
        }
        catch (ChatException exception)
        {
            return exception.Message;
        }
        catch (Exception exception)
        {
            return $"{answer.Caller.Name} failed: {exception.Message}";
        }
    }

    private void Watch(in Change change)
    {
        if (change is not { Kind: ChangeKind.ComponentAdded, NewValue: StopRequested })
        {
            return;
        }

        var chat = change.EntityId;
        if (_running.Keys.FirstOrDefault(answer => answer.Chat == chat) is { } answer)
        {
            answer.Stop(Stopped);
            answer.Patience = new Timer(_ => Post(() => Finish(answer, null)), null, Patience, Timeout.InfiniteTimeSpan);
        }
    }

    private void Finish(RunningAnswer answer, string? failed)
    {
        if (!_running.Remove(answer, out var module))
        {
            return;
        }

        if (_running.Count == 0)
        {
            World.Registry.ChangeEmitted -= Watch;
        }

        if (!answer.Work.IsCompleted)
        {
            _abandoned.Add((module, answer.Work));
        }

        Copy(answer);
        answer.End();
        foreach (var call in answer.Written)
        {
            GiveUp(answer, call);
        }

        foreach (var child in World.ChildrenOf(answer.Id))
        {
            if (World.Get<ToolCall>(child) is { State: ToolCallState.Running } call)
            {
                World.Set(child, call with { State = ToolCallState.Failed, Answer = Stopped });
            }
        }

        // Whatever a module says after it was told to stop is only a consequence of that.
        if ((answer.StopReason ?? failed) is { } reason)
        {
            World.Set(answer.Id, new Failed(Hide(reason)));
        }

        World.Remove<Answering>(answer.Id);
        World.Remove<StopRequested>(answer.Chat);
        _files.Save(answer.Chat);
    }

    private void Copy(RunningAnswer answer)
    {
        var (text, spent) = answer.Take();
        text = Hide(text);
        if (World.Get<Message>(answer.Id)?.Text != text)
        {
            World.Set(answer.Id, new Message(text));
        }

        if (spent > 0 && World.Get<Cost>(answer.Id)?.Dollars != spent)
        {
            World.Set(answer.Id, new Cost(spent));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Commands and what they change
    // ---------------------------------------------------------------------------------------------------------

    private Task<T> OnMain<T>(Func<T> function)
    {
        return _dispatcher.InvokeAsync(() =>
        {
            lock (_levels)
            lock (World.Gate)
            {
                return function();
            }
        });
    }

    private static void RequireRunning(RunningAnswer answer)
    {
        if (answer.IsOver || answer.Stopping.IsCancellationRequested)
        {
            throw new OperationCanceledException("The answer was stopped.");
        }
    }

    private (StableId Call, Dictionary<LevelSession, LevelUndoStep[]> Before, WrittenCall? Written) BeginCall(RunningAnswer answer, CommandCaller caller, ToolCall call)
    {
        RequireRunning(answer);
        Copy(answer);
        var written = WrittenFor(answer, call);
        StableId id;
        if (written is { Id: { IsNone: false } row } && World.Has<ToolCall>(row))
        {
            // The same line in the chat goes on: it was being written, and now it runs.
            World.Remove<Writing>(id = row);
            World.Set(id, call);
        }
        else
        {
            id = World.Add(answer.Id, call);
        }

        _files.SaveSoon(answer.Chat);
        return (id, Steps(caller, false), written);
    }

    private bool EndCall(RunningAnswer answer, CommandCaller caller, StableId call, Dictionary<LevelSession, LevelUndoStep[]> before, CommandResult result, WrittenCall? written)
    {
        if (written != null)
        {
            // In the same step as what the command did, so that no picture has both or neither.
            answer.Forget(written);
            EndPreview(written.Draft);
        }

        if (World.Get<ToolCall>(call) is not { } running)
        {
            return false; // The chat is gone, because another project was opened.
        }

        var text = TextOf(result);
        World.Set(call, running with
        {
            State = result.Status == CommandStatus.Failure ? ToolCallState.Failed : ToolCallState.Done,
            Answer = text.Length > ChatWorld.LongestKeptAnswer ? text[..ChatWorld.LongestKeptAnswer] + " …" : text
        });
        Note(answer, caller, before);
        _files.SaveSoon(answer.Chat);
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Calls that are still being written. Only the main thread touches levels while there is one, so a preview needs no more than the gate.
    // ---------------------------------------------------------------------------------------------------------

    private void FollowWriting(RunningAnswer answer)
    {
        var hasMore = false;
        foreach (var call in answer.Written.Where(call => !call.HasCome))
        {
            var (isNew, isGivenUp) = call.Take();
            if (isGivenUp)
            {
                GiveUp(answer, call);
                continue;
            }

            var draft = call.Draft;
            if (call.Id.IsNone)
            {
                // An agent can write down a command that there is not, or not for it. That is in the chat, but nobody shows what it would do.
                var command = _gateway.List(draft.Caller).FirstOrDefault(offered => offered.Descriptor.Name == draft.Command)?.Descriptor;
                call.List = (command?.Parameters.FirstOrDefault(parameter => parameter.Rest) ?? command?.Parameters.FirstOrDefault(parameter => parameter.IsArray))?.Name;
                call.IsShown = command != null;
                call.Id = World.Add(answer.Id, new ToolCall(Hide(draft.Command), "", "", ToolCallState.Running));
                isNew = true;
            }

            if (isNew)
            {
                var label = draft.Input.Values.TryGetValue("label", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString()! : "";
                var writing = new Writing(Hide(label), call.List == null ? 0 : draft.Input.ItemsOf(call.List).Count);
                if (World.Get<Writing>(call.Id) != writing)
                {
                    World.Set(call.Id, writing);
                }
            }

            if (call.IsShown && (isNew || call.HasMore) && _dispatcher.IsMainThread)
            {
                call.HasMore = false;
                call.IsShown = TryPreview(draft, preview => call.HasMore |= preview.Show(draft));
                hasMore |= call.HasMore;
            }
        }

        if (hasMore)
        {
            answer.Post();
        }
    }

    /// <summary>The call that was being written and has come now, or null when it was not announced.</summary>
    private static WrittenCall? WrittenFor(RunningAnswer answer, ToolCall call)
    {
        var open = answer.Written.Where(written => !written.HasCome && written.Draft.Command == call.Command).ToList();
        open.ForEach(written => written.Take());

        // With several at once the text tells which it is. What sends the call may write the same JSON a little differently.
        var found = open.Count > 1 ? open.Find(written => IsSame(written.Draft.Input.Text, call.Input)) ?? open[0] : open.FirstOrDefault();
        if (found != null)
        {
            found.HasCome = true;
        }

        return found;

        static bool IsSame(string a, string b)
        {
            try
            {
                using var first = JsonDocument.Parse(a);
                using var second = JsonDocument.Parse(b);
                return JsonElement.DeepEquals(first.RootElement, second.RootElement);
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }

    // It never came, so it leaves nothing behind. One that has come was a call like any other.
    private void GiveUp(RunningAnswer answer, WrittenCall call)
    {
        answer.Forget(call);
        EndPreview(call.Draft);
        if (!call.HasCome && World.Registry.TryGetEntity(call.Id, out var entity))
        {
            World.Registry.Destroy(entity);
        }
    }

    private void EndPreview(CommandDraft draft)
    {
        if (draft.IsOver)
        {
            return;
        }

        draft.IsOver = true;
        if (_dispatcher.IsMainThread)
        {
            TryPreview(draft, preview => preview.End(draft));
        }
        else if (_dispatcher.IsBound)
        {
            Post(() => TryPreview(draft, preview => preview.End(draft)));
        }
    }

    // A preview is only a picture. One that fails must not take the answer with it.
    private bool TryPreview(CommandDraft draft, Action<ICommandPreview> action)
    {
        try
        {
            foreach (var preview in _packet.GetInstances<ICommandPreview>().Where(preview => preview.Command == draft.Command))
            {
                action(preview);
            }

            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>The undo steps in all open levels: of the agent, and of the person when a command works in their name, like those of the map editor.</summary>
    private Dictionary<LevelSession, LevelUndoStep[]> Steps(CommandCaller caller, bool withPerson)
    {
        var user = caller.ToString();
        return _workspace.Documents.SelectMany(document => document.Sessions)
            .Where(session => session.Kind == LevelUserKind.Agent ? session.User == user : withPerson)
            .ToDictionary(session => session, session => session.History.Undo.ToArray());
    }

    private void Note(RunningAnswer answer, CommandCaller caller, Dictionary<LevelSession, LevelUndoStep[]> before)
    {
        // A session that began with this command had no steps before.
        var withPerson = before.Keys.Any(session => session.Kind != LevelUserKind.Agent);
        foreach (var (session, steps) in Steps(caller, withPerson))
        {
            var old = before.GetValueOrDefault(session) ?? [];
            var added = steps.Except(old, ReferenceEqualityComparer.Instance).Cast<LevelUndoStep>().ToList();

            // When the list is full the oldest drop out, which does not take them back.
            if (steps.Length < LevelHistory.Capacity)
            {
                foreach (var gone in old.Except(steps, ReferenceEqualityComparer.Instance).Cast<LevelUndoStep>())
                {
                    Forget(answer, gone, added.Count > 0);
                }
            }

            foreach (var step in added)
            {
                var objects = step.Changes.Select(change => change.EntityId).Distinct().Take(MostObjects);
                World.Add(answer.Id, new LevelChange(step, step.Label, session.Document.Path, [.. objects]));
            }
        }
    }

    // The agent took a step back itself, or put another one in its place.
    private void Forget(RunningAnswer answer, LevelUndoStep step, bool isReplaced)
    {
        foreach (var message in World.ChildrenOf(answer.Chat))
        {
            foreach (var child in World.ChildrenOf(message).ToList())
            {
                if (World.Get<LevelChange>(child) is not { } change || !ReferenceEquals(change.Step, step))
                {
                    continue;
                }

                if (isReplaced && message == answer.Id && World.Registry.TryGetEntity(child, out var entity))
                {
                    World.Registry.Destroy(entity);
                }
                else
                {
                    World.Set(child, change with { IsUndone = true });
                }
            }
        }
    }

    private IEnumerable<string> TakeBack(StableId id)
    {
        var change = World.Get<LevelChange>(id)!.Value;
        if (change.Step is not { } step)
        {
            throw new LevelEditException("nothing_to_undo", "This cannot be taken back any more: Fluint was closed since, and the history of a level is not saved.");
        }

        var session = _workspace.Documents.SelectMany(document => document.Sessions).FirstOrDefault(user => user.History.Undo.Any(own => ReferenceEquals(own, step)));
        if (session == null)
        {
            throw new LevelEditException("nothing_to_undo", $"\"{change.Label}\" cannot be taken back any more: it was undone already, or its level is closed.");
        }

        var result = (_editor ?? throw new LevelEditException("not_loaded", "This program has no level editor.")).Undo(session, step);
        World.Set(id, change with { IsUndone = true });

        // The editor speaks to the one who did it. Here the person reads it, and they may be the one who changed it.
        return result.Warnings.Select(warning => warning.Replace(" after you.", " since."));
    }

    private string TextOf(CommandResult result)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(result.Message))
        {
            parts.Add(result.Message);
        }

        if (result.Data != null)
        {
            try
            {
                parts.Add(JsonSerializer.Serialize(result.Data, result.Data.GetType()));
            }
            catch (Exception exception) when (exception is NotSupportedException or JsonException or InvalidOperationException)
            {
                parts.Add(result.Data.ToString() ?? "");
            }
        }

        if (result.Image != null)
        {
            parts.Add("There is a picture, which cannot be passed on in the chat yet.");
        }

        var text = parts.Count == 0 ? "Done." : string.Join('\n', parts);
        return Hide(result.Status == CommandStatus.Failure ? ChatWorld.FailedPrefix + text : text);
    }

    // Everything that gets into the world goes through this, and so everything that is shown or saved.
    private string Hide(string text)
    {
        return _secrets?.Hide(text) ?? text;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rules
    // ---------------------------------------------------------------------------------------------------------

    // The commands are hidden from agents already. This also holds when somebody put one on the list of allowed commands,
    // and when an agent clicks a button with scripted input.
    private void RequirePerson(string what)
    {
        if (CommandContext.Current is { Caller.Kind: CommandCallerKind.Agent } || _inputScript is { IsAgentPlaying: true })
        {
            throw new LevelEditException("person_only", $"Only the person at this computer can {what}, not an agent.", "Ask them.");
        }
    }

    private void RequireMine(StableId chat)
    {
        if (!World.Has<Agent>(chat))
        {
            throw new LevelEditException("unknown_chat", $"There is no chat {chat}.");
        }

        if (World.Get<Failed>(chat) is { } damaged)
        {
            throw new LevelEditException("damaged_file", damaged.Reason);
        }

        // An agent has the rights of its player, so nobody can let somebody else's work for them.
        if (!IsMine(chat))
        {
            throw new LevelEditException("not_yours", $"This is a chat of {World.PlayerOf(chat)}. You can read it.", "Start one of your own.");
        }
    }

    private bool IsMine(StableId chat)
    {
        return World.PlayerOf(chat) == _workspace.Map.User;
    }

    private IEnumerable<IChatAgent> Modules()
    {
        return _packet.GetInstances<IChatAgent>().Where(module => !_leaving.Contains(module) && module.IsOffered);
    }

    // Not asked on every frame, because that is a question to the system.
    private bool HasKey(ChatKey key)
    {
        if (_key.Name != key.Name || Environment.TickCount64 - _key.LookedAt > 2000)
        {
            _key = (key.Name, Environment.TickCount64, _secrets is { Unavailable: null } && _secrets.Has(key.Name));
        }

        return _key.Has;
    }

    private IChatAgent? Find(string name)
    {
        return Modules().FirstOrDefault(module => string.Equals(module.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private IChatAgent Require(string? name)
    {
        if (name != null && Find(name) is { } module)
        {
            return module;
        }

        var there = Agents;
        throw new LevelEditException("unknown_agent", name == null ? "There is no agent that could answer." : $"There is no agent called \"{name}\".",
            there.Count == 0 ? "Load a module with one." : $"There is {string.Join(", ", there)}.");
    }

    private static string ModelFor(IChatAgent module, string? model)
    {
        return string.IsNullOrWhiteSpace(model) ? module.Models.FirstOrDefault() ?? "" : model.Trim();
    }

    private static string TitleFor(string text)
    {
        const int longest = 60;
        var line = text.ReplaceLineEndings("\n").Split('\n')[0].Trim();
        if (line.Length <= longest)
        {
            return line;
        }

        var end = line.LastIndexOf(' ', longest);
        return line[..(end > 20 ? end : char.IsHighSurrogate(line[longest - 1]) ? longest - 1 : longest)] + "…";
    }

    private List<ChatTurn> Before(StableId chat)
    {
        return World.ChildrenOf(chat).Select(id => new ChatTurn(World.Get<Author>(id) ?? default, World.Get<Message>(id)?.Text ?? "",
            World.Get<Attached>(id)?.Objects ?? [],
            [.. World.ChildrenOf(id).Select(child => World.Get<ToolCall>(child)).OfType<ToolCall>()], World.Get<LookingAt>(id))).ToList();
    }
}
