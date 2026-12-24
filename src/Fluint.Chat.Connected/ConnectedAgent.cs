//
// ConnectedAgent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;

namespace Fluint.Chat.Connected;

/// <summary>Lets an agent answer that the person runs themselves, and that is connected to Fluint over MCP.</summary>
/// <remarks>
///     <para>
///         Fluint starts no program and signs in nowhere. The agent asks for a message with <c>chat-wait</c> and answers with
///         <c>chat-answer</c>. What it does with other commands in between is noted with the answer.
///     </para>
///     <para>Only who is connected and what they answer now is kept here. Nothing of the module is called while the lock is held.</para>
/// </remarks>
public sealed class ConnectedAgent(ICommandGateway gateway) : IChatAgent, IDisposable
{
    private const string StartLine = "claude \"answer the chat in Fluint\"";

    /// <summary>What an agent hears once when its answer was stopped.</summary>
    internal const string StoppedText = "The person stopped this answer. Do nothing more for that message. Call chat-wait for the next one.";

    /// <summary>Between two calls an agent thinks. After this long it is not waiting for messages any more.</summary>
    private const long ThinksAtMost = 60_000;

    /// <summary>While it answers it may think longer, or its own program asks the person something.</summary>
    private const long SilentAtMost = 5 * 60_000;

    private readonly List<Asked> _asked = [];
    private readonly Dictionary<CommandCaller, Connection> _connections = [];
    private readonly Lock _gate = new();

    public string Name => "Connected agent";

    public ChatAgentState State
    {
        get
        {
            lock (_gate)
            {
                var there = _connections.Values.Where(connection => connection.IsThere).ToList();
                if (there.Count == 0)
                {
                    return new ChatAgentState(false, "No agent is waiting. Start your own in a terminal, for example with this line.", StartLine);
                }

                var free = there.Where(connection => !connection.IsBusy).Select(connection => connection.Caller.Name).ToList();
                return new ChatAgentState(true, free.Count switch
                {
                    0 => $"{there[0].Caller.Name} is answering. The next message comes after that.",
                    1 => $"{free[0]} is waiting for a message.",
                    _ => $"{string.Join(", ", free)} are waiting for a message."
                });
            }
        }
    }

    public async Task Answer(IAnswer answer, CancellationToken stop)
    {
        var asked = new Asked(answer, stop);
        lock (_gate)
        {
            if (_connections.Values.Where(connection => connection.Waiting != null).MinBy(connection => connection.WaitsSince) is { } first)
            {
                first.Current = asked;
                first.EndWait();
            }
            else
            {
                _asked.Add(asked);
            }
        }

        try
        {
            while (await Task.WhenAny(asked.Done.Task, Task.Delay(1000, stop)).ConfigureAwait(false) != asked.Done.Task)
            {
                stop.ThrowIfCancellationRequested();
                Check(asked);
            }

            await asked.Done.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _asked.Remove(asked);

                // A stopped one stays until its agent has heard of it.
                if (!stop.IsCancellationRequested && Holder(asked) is { } holder)
                {
                    holder.Current = null;
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var connection in _connections.Values)
            {
                connection.EndWait();
                connection.Following?.Dispose();
            }

            _connections.Clear();
        }
    }

    /// <summary>Waits until there is a message for this agent. One that it has not finished comes again.</summary>
    internal (IAnswer? Message, bool IsStopped) Wait(CommandCaller caller, TimeSpan atMost)
    {
        Connection connection;
        Task wait;
        lock (_gate)
        {
            Forget();
            if (!_connections.TryGetValue(caller, out connection!))
            {
                connection = new Connection(this, caller);
                connection.Following = gateway.Follow(caller, connection);
                _connections.Add(caller, connection);
            }

            connection.Seen = Environment.TickCount64;
            connection.EndWait();
            if (connection.Current == null && _asked.Find(asked => !asked.Stop.IsCancellationRequested) is { } next)
            {
                _asked.Remove(next);
                connection.Current = next;
            }

            if (connection.Current != null)
            {
                return Take(connection);
            }

            wait = connection.BeginWait();
        }

        wait.Wait(atMost);
        lock (_gate)
        {
            connection.Seen = Environment.TickCount64;
            if (connection.Waiting?.Task == wait)
            {
                connection.EndWait();
            }

            return Take(connection);
        }
    }

    /// <summary>Adds to the answer of this agent, and ends it when it is finished.</summary>
    /// <returns>What is wrong, or null.</returns>
    internal string? Write(CommandCaller caller, string text, bool isDone)
    {
        Asked asked;
        lock (_gate)
        {
            if (!_connections.TryGetValue(caller, out var connection) || connection.Current is not { } current)
            {
                return "There is no message that you are answering. Call chat-wait to get one.";
            }

            connection.Seen = Environment.TickCount64;
            if (current.Stop.IsCancellationRequested)
            {
                connection.Current = null;
                return StoppedText;
            }

            if (isDone && !current.HasText && string.IsNullOrWhiteSpace(text))
            {
                return "The person would see an empty answer. Say in a sentence what you did.";
            }

            asked = current;
            if (!string.IsNullOrWhiteSpace(text))
            {
                text = asked.HasText ? $"\n\n{text.Trim()}" : text.Trim();
                asked.HasText = true;
            }

            if (isDone)
            {
                connection.Current = null;
            }
        }

        asked.Answer.Write(text);
        if (isDone)
        {
            asked.Done.TrySetResult();
        }

        return null;
    }

    private static (IAnswer?, bool) Take(Connection connection)
    {
        if (connection.Current is not { } current)
        {
            return (null, false);
        }

        if (current.Stop.IsCancellationRequested)
        {
            connection.Current = null;
            return (null, true);
        }

        return (current.Answer, false);
    }

    private Connection? Holder(Asked asked)
    {
        return _connections.Values.FirstOrDefault(connection => connection.Current == asked);
    }

    // Nobody may take the message any more, or whoever took it is silent.
    private void Check(Asked asked)
    {
        lock (_gate)
        {
            if (asked.Done.Task.IsCompleted)
            {
                return;
            }

            if (Holder(asked) is { } holder)
            {
                if (holder is { Running: 0 } && holder.Silence > SilentAtMost)
                {
                    throw new ChatException($"{holder.Caller.Name} has done nothing for five minutes. Look into its terminal, and send the message again.");
                }
            }
            else if (!_connections.Values.Any(connection => connection.IsThere))
            {
                throw new ChatException($"No agent is waiting for messages. Start one in a terminal, for example with {StartLine}, and send the message again.");
            }
        }
    }

    // Those that have not said goodbye.
    private void Forget()
    {
        foreach (var connection in _connections.Values.Where(connection => !connection.IsThere && connection.Current == null).ToList())
        {
            connection.Following?.Dispose();
            _connections.Remove(connection.Caller);
        }
    }

    /// <summary>A message and its answer.</summary>
    private sealed class Asked(IAnswer answer, CancellationToken stop)
    {
        public IAnswer Answer => answer;

        public CancellationToken Stop => stop;

        public TaskCompletionSource Done
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool HasText
        {
            get;
            set;
        }
    }

    /// <summary>One agent that has asked for messages. All of it is guarded by the lock.</summary>
    private sealed class Connection(ConnectedAgent owner, CommandCaller caller) : ICommandFollower
    {
        public CommandCaller Caller => caller;

        public IDisposable? Following
        {
            get;
            set;
        }

        public Asked? Current
        {
            get;
            set;
        }

        public long Seen
        {
            get;
            set;
        }

        public int Running
        {
            get;
            private set;
        }

        public TaskCompletionSource? Waiting
        {
            get;
            private set;
        }

        public long WaitsSince
        {
            get;
            private set;
        }

        public long Silence => Environment.TickCount64 - Seen;

        public bool IsBusy => Current is { Stop.IsCancellationRequested: false };

        public bool IsThere => Waiting != null || IsBusy || Running > 0 || Silence < ThinksAtMost;

        public Task BeginWait()
        {
            Waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            WaitsSince = Environment.TickCount64;
            return Waiting.Task;
        }

        public void EndWait()
        {
            Waiting?.TrySetResult();
            Waiting = null;
        }

        public CommandResult Run(CommandDescriptor command, string arguments, Func<CommandResult> run)
        {
            if (command.Name is ChatWait.Name or ChatAnswer.Name)
            {
                return run();
            }

            Asked? asked;
            lock (owner._gate)
            {
                // It does something else, so it does not listen any more to a wait that still runs.
                Seen = Environment.TickCount64;
                EndWait();
                asked = Current;
                if (asked is { Stop.IsCancellationRequested: true })
                {
                    return Stopped();
                }

                Running++;
            }

            try
            {
                return asked == null ? run() : asked.Answer.Include(caller, command, arguments, run);
            }
            catch (OperationCanceledException) when (asked != null)
            {
                lock (owner._gate)
                {
                    return Current == asked ? Stopped() : CommandResult.Error("The answer was finished before this was done. Do it again if it is still needed.");
                }
            }
            finally
            {
                lock (owner._gate)
                {
                    Running--;
                    Seen = Environment.TickCount64;
                }
            }
        }

        public void Left()
        {
            Asked? asked;
            lock (owner._gate)
            {
                asked = Current;
                Current = null;
                EndWait();
                Following?.Dispose();
                owner._connections.Remove(caller);
            }

            asked?.Done.TrySetException(new ChatException($"{caller.Name} has gone before the answer was finished."));
        }

        // Every command is refused until the agent asks for the next message: it may have sent several at once.
        private static CommandResult Stopped()
        {
            return CommandResult.Error(StoppedText);
        }
    }
}
