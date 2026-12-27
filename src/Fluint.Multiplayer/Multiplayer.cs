//
// Multiplayer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Modularity;
using Fluint.Layer.Multiplayer;
using Fluint.Layer.Networking;
using Fluint.Layer.Threading;

namespace Fluint.Multiplayer;

/// <summary>Opens and closes the connections and calls <see cref="HostSide" /> or <see cref="GuestSide" /> every frame.</summary>
public sealed class Multiplayer : IMultiplayer, IModuleUser, IDisposable
{
    private readonly ConcurrentQueue<(Line Line, string Name)> _arrivals = [];
    private readonly IInputScript? _inputScript;
    private readonly ILogger? _logger;
    private readonly MainLoop _loop;
    private readonly IMainThreadDispatcher _dispatcher;
    private readonly ModulePacket _packet;
    private readonly IPrefabs? _prefabs;
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly LevelWorkspace _workspace;
    private JoinCode? _code;
    private GuestSide? _guest;
    private HostSide? _host;
    private bool _isDisposed;
    private bool _isJoining;
    private TaskCompletionSource<LevelDocument>? _joined;
    private INetworkListener? _listener;
    private int _openLines;
    private LevelDocument? _replaced;
    private CancellationTokenSource _stopConnections = new();
    private CancellationTokenSource _stopListening = new();
    private INetworkTransport? _transport; // The one in use, while a level is shared.

    public Multiplayer(LevelWorkspace workspace, ModulePacket packet, IMainThreadDispatcher dispatcher, IPrefabs? prefabs = null,
        IInputScript? inputScript = null, ILogger? logger = null)
    {
        _workspace = workspace;
        _packet = packet;
        _prefabs = prefabs;
        _dispatcher = dispatcher;
        _inputScript = inputScript;
        _logger = logger;
        _loop = new MainLoop(dispatcher, Tick);
    }

    public LevelDocument? Document => _host?.Document ?? (_guest is { IsReady: true } guest ? guest.Document : null);

    public string? Invitation
    {
        get
        {
            RequirePerson("see the invitation");
            return _listener is { } listener && _code is { } code ? Fluint.Multiplayer.Invitation.Write(listener.Address, code.Value) : null;
        }
    }

    private long Now => _time.ElapsedMilliseconds;

    // ---------------------------------------------------------------------------------------------------------
    // Hosting
    // ---------------------------------------------------------------------------------------------------------

    public string Host(LevelDocument document, string name, int port = 0)
    {
        ArgumentNullException.ThrowIfNull(document);
        RequirePerson("open a level to others");
        var shown = PersonNames.Require(name);
        if (port is < 0 or > 65535)
        {
            throw new LevelEditException("invalid_port", $"{port} is not a port.", "Use 0 for any free one.");
        }

        return OnMain(() =>
        {
            RequireFree();
            if (!_workspace.Documents.Contains(document) || document.Sharing is { Me: not LevelSharing.HostNumber })
            {
                throw new LevelEditException("not_yours", "Only a level that is open here and belongs to you can be shared.");
            }

            if (document.Registry.EntityCount > Limits.Objects)
            {
                throw new LevelEditException("too_big", $"A shared level can have {Limits.Objects} objects.");
            }

            var transport = ChooseTransport();
            INetworkListener listener;
            try
            {
                listener = transport.Listen(port);
            }
            catch (IOException exception)
            {
                throw new LevelEditException("cannot_listen", exception.Message, "Use another port, or 0 for any free one.");
            }

            _transport = transport;
            _listener = listener;
            _code = new JoinCode(() => Now);
            _stopListening = CancellationTokenSource.CreateLinkedTokenSource(_stopConnections.Token);
            _host = new HostSide(document, _workspace.Map, shown, _prefabs);
            _ = ListenAsync(listener, _code, _stopListening.Token);
            return Fluint.Multiplayer.Invitation.Write(listener.Address, _code.Value);
        });
    }

    public void Allow(int person, LevelAccess access, bool agents = false)
    {
        RequirePerson("change what somebody may do");
        OnMain(() =>
        {
            RequireHost().Allow(person, access, agents);
            return true;
        });
    }

    public void AllowCopies(bool allowed)
    {
        RequirePerson("allow copies");
        OnMain(() =>
        {
            RequireHost().AllowCopies(allowed);
            return true;
        });
    }

    public string Remove(int person)
    {
        RequirePerson("remove somebody");
        return OnMain(() =>
        {
            RequireHost().Remove(person);
            _code!.Renew();
            return Fluint.Multiplayer.Invitation.Write(_listener!.Address, _code.Value);
        });
    }

    private async Task ListenAsync(INetworkListener listener, JoinCode code, CancellationToken cancellation)
    {
        // Not disposed here: whoever is still being greeted when the listening ends gives their place back later.
        var strangers = new SemaphoreSlim(Limits.StrangersAtOnce);
        try
        {
            while (true)
            {
                var connection = await listener.AcceptAsync(cancellation).ConfigureAwait(false);
                if (strangers.Wait(0, CancellationToken.None))
                {
                    _ = GreetAsync(connection, code, strangers, cancellation);
                }
                else
                {
                    connection.Dispose();
                }

                // Nobody needs to come in faster than this, and trying codes should not be quick.
                await Task.Delay(Limits.StrangersPause, cancellation).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                _logger?.Error(exception, "Nobody can join the shared level any more.");
            }
        }
    }

    /// <summary>Finds out whether somebody knows the code. Until then they get as good as nothing from us.</summary>
    private async Task GreetAsync(INetworkConnection connection, JoinCode code, SemaphoreSlim strangers, CancellationToken cancellation)
    {
        var isIn = false;
        try
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            patience.CancelAfter(TimeSpan.FromSeconds(Limits.HelloSeconds));
            var bytes = await connection.ReceiveAsync(Limits.HelloBytes, patience.Token).ConfigureAwait(false);
            if (bytes == null || Message.Read(bytes) is not Hello hello)
            {
                return;
            }

            var refusal = hello.Version != Message.Protocol ? "This is another version of Fluint."
                : code.Try(hello.Code) switch
                {
                    CodeAnswer.Wrong => "The code is wrong. Ask for the invitation again.",
                    CodeAnswer.NotNow => "Too many wrong codes came in. Try again in a minute.",
                    _ => PersonNames.Clean(hello.Name) == null ? "Use letters and digits for your name." : null
                };
            if (refusal != null)
            {
                await connection.SendAsync(new Bye(refusal).ToBytes(), patience.Token).ConfigureAwait(false);

                // Closing at once could throw the answer away before it was read.
                await connection.ReceiveAsync(Limits.HelloBytes, patience.Token).ConfigureAwait(false);
                return;
            }

            isIn = true;
            var line = new Line(true);
            _arrivals.Enqueue((line, PersonNames.Clean(hello.Name)!));
            _ = KeepAsync(connection, line, Limits.GuestMessageBytes, true);
            _loop.Wake();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger?.Debug("Somebody who tried to join sent nothing useful.");
        }
        finally
        {
            strangers.Release();
            if (!isIn)
            {
                connection.Dispose();
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Joining
    // ---------------------------------------------------------------------------------------------------------

    public async Task<LevelDocument> JoinAsync(string invitation, string name)
    {
        var shown = PersonNames.Require(name);
        if (!Fluint.Multiplayer.Invitation.TryRead(invitation, out var address, out var code))
        {
            throw new LevelEditException("invalid_invitation", "This is not an invitation.", "It looks like 127.0.0.1:47123/K7QF2-9XHBD.");
        }

        var (transport, stop) = OnMain(() =>
        {
            RequireFree();
            _transport = ChooseTransport();
            _isJoining = true;
            return (_transport, _stopConnections.Token);
        });
        Task<LevelDocument> joined;
        try
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
            patience.CancelAfter(TimeSpan.FromSeconds(Limits.HelloSeconds));
            var connection = await transport.ConnectAsync(address, patience.Token).ConfigureAwait(false);
            joined = OnMain(() =>
            {
                if (stop.IsCancellationRequested)
                {
                    connection.Dispose();
                    throw new OperationCanceledException(stop);
                }

                var line = new Line(false);
                line.Send(new Hello(Message.Protocol, code, shown));
                _replaced = _guest?.Document ?? EndedLevel();
                _guest = new GuestSide(line, _workspace.Map);
                _joined = new TaskCompletionSource<LevelDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
                _ = KeepAsync(connection, line, Limits.HostMessageBytes, false);
                return _joined.Task;
            });
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException)
        {
            if (stop.IsCancellationRequested)
            {
                throw new LevelEditException("closed", "A module was replaced before the level was here.", "Try again.");
            }

            OnMain(() =>
            {
                _isJoining = false;
                StopWhenIdle();
                return true;
            });
            throw new LevelEditException("no_answer", exception is IOException ? exception.Message : "Nobody answers there.",
                "Is the level still shared? Ask for the invitation again.");
        }

        return await joined.ConfigureAwait(false);
    }

    private void FollowHost(GuestSide guest)
    {
        guest.Pump(Now);
        if (_joined is { } joined)
        {
            if (guest is { EndReason: null, IsReady: false })
            {
                return;
            }

            _joined = null;
            _isJoining = false;
            if (guest is { IsReady: true, Document: { } document })
            {
                Open(document);
                joined.SetResult(document);
            }
            else
            {
                _guest = null;
                joined.SetException(new LevelEditException("not_let_in", guest.EndReason!, "Ask for the invitation again."));
                StopWhenIdle();
                return;
            }
        }

        if (guest.EndReason != null)
        {
            _logger?.Warning("The shared level ended: {0}", guest.Document?.Sharing?.EndReason);
            _guest = null; // The level stays open, as a picture of the last state.
            StopWhenIdle();
        }
        else if (!_workspace.Documents.Contains(guest.Document!))
        {
            Leave();
        }
    }

    private void Open(LevelDocument document)
    {
        // Joining again after the connection was lost: the new copy takes the place of the old one.
        var index = _replaced == null ? -1 : _workspace.Documents.IndexOf(_replaced);
        if (index >= 0)
        {
            _workspace.Documents[index] = document;
        }
        else
        {
            _workspace.Documents.Add(document);
        }

        _workspace.Current = document;
        _replaced = null;
    }

    // One that this module, or the one before it, left open after the connection was gone.
    private LevelDocument? EndedLevel()
    {
        return _workspace.Documents.Find(document => document.Sharing is { State: LevelSharingState.Ended, Me: not LevelSharing.HostNumber });
    }

    // ---------------------------------------------------------------------------------------------------------
    // Leaving
    // ---------------------------------------------------------------------------------------------------------

    public void Leave()
    {
        OnMain(() =>
        {
            if (_host is { } host)
            {
                StopHosting($"{host.Name} stopped sharing the level.", "You stopped sharing the level.");
                host.Document.Sharing = null;
            }
            else if (_isJoining)
            {
                throw new LevelEditException("still_joining", "The level is not here yet.", "Wait a moment.");
            }
            else if ((_guest?.Document ?? EndedLevel()) is { } document)
            {
                _guest?.Leave("They left.", "You left the level.");
                _guest = null;
                Close(document);
            }
            else
            {
                throw new LevelEditException("not_shared", "No level is shared.");
            }

            StopWhenIdle();
            return true;
        });
    }

    private void Close(LevelDocument document)
    {
        if (document.Sharing!.MaySave)
        {
            // An ordinary level from now on, which is in no file yet.
            document.Sharing = null;
            document.SavedRevision = -1;
            return;
        }

        _workspace.Documents.Remove(document);
        if (_workspace.Current == document)
        {
            _workspace.Current = _workspace.Documents.LastOrDefault();
        }
    }

    private void StopHosting(string reasonForGuests, string reasonHere)
    {
        _stopListening.Cancel();
        _listener?.Dispose();
        _listener = null;
        _code = null;
        _host?.Stop(reasonForGuests, reasonHere);
        _host = null;
        TurnAway(reasonForGuests);
    }

    private void TurnAway(string reason)
    {
        while (_arrivals.TryDequeue(out var arrival))
        {
            arrival.Line.Finish(reason);
        }
    }

    /// <summary>Called when the program ends and when this module is replaced by a new version of itself.</summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _loop.Dispose();
        EndForModule("The multiplayer module was replaced or closed, which ended the connection.");
    }

    /// <summary>Called before modules are replaced. The connection ends when the transport is one of them.</summary>
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        if (_transport is { } transport && leaving.Contains(transport))
        {
            EndForModule("The network module was replaced or removed, which ended the connection.");
            StopWhenIdle();
        }

        return new Nothing();
    }

    private void EndForModule(string here)
    {
        if (_host is { } host)
        {
            StopHosting($"The connection to {host.Name} was closed, because their program ended or replaced a module.", $"{here} The level is no longer shared.");
        }

        _guest?.Leave("Their program ended or replaced a module.", here);
        _guest = null;
        _isJoining = false;
        _joined?.TrySetException(new LevelEditException("closed", here));
        _joined = null;

        // Time for the goodbye to get out. The threads that send it do not need this one.
        SpinWait.SpinUntil(() => Volatile.Read(ref _openLines) == 0, 1000);
        _stopConnections.Cancel();
        SpinWait.SpinUntil(() => Volatile.Read(ref _openLines) == 0, 1000);
        _stopConnections = new CancellationTokenSource();
        _transport = null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Every frame
    // ---------------------------------------------------------------------------------------------------------

    private void Tick()
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            if (_host is { } host)
            {
                if (!_workspace.Documents.Contains(host.Document))
                {
                    Leave(); // The person closed the level.
                    return;
                }

                while (_arrivals.TryDequeue(out var arrival))
                {
                    host.Welcome(arrival.Line, arrival.Name, Now);
                }

                host.Pump(Now);
            }
            else
            {
                TurnAway("The level is no longer shared.");
            }

            if (_guest is { } guest)
            {
                FollowHost(guest);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A fault here would come back in every frame. Better no shared level than a broken program.
            _logger?.Error(exception, "Sharing the level failed.");
            const string reason = "Sharing the level failed because of a fault in the program.";
            StopHosting(reason, reason);
            _guest?.Leave(reason, reason);
            _guest = null;
            _isJoining = false;
            _joined?.TrySetException(new LevelEditException("fault", $"{reason} {exception.Message}"));
            _joined = null;
            StopWhenIdle();
        }
    }

    private async Task KeepAsync(INetworkConnection connection, Line line, int longest, bool isGuest)
    {
        Interlocked.Increment(ref _openLines);
        try
        {
            await Connection.RunAsync(connection, line, longest, isGuest, _loop.Wake, _stopConnections.Token).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _openLines);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rules
    // ---------------------------------------------------------------------------------------------------------

    // Commands for the person are hidden from agents already. This also holds when somebody put one on the list of
    // allowed commands, and when an agent clicks a button with scripted input.
    private void RequirePerson(string what)
    {
        if (CommandContext.Current is { Caller.Kind: CommandCallerKind.Agent } || _inputScript is { IsAgentPlaying: true })
        {
            throw new LevelEditException("person_only", $"Only the person at this computer can {what}, not an agent.", "Ask them.");
        }
    }

    private void RequireFree()
    {
        if (_host != null || _guest is { EndReason: null } || _isJoining)
        {
            throw new LevelEditException("already_shared", "A level is shared already, and only one can be at a time.", "Use share-leave first.");
        }
    }

    // Never a guess: one of several could reach further than this person wants.
    private INetworkTransport ChooseTransport()
    {
        var transports = _packet.GetInstances<INetworkTransport>().ToArray();
        return transports.Length switch
        {
            1 => transports[0],
            0 => throw new LevelEditException("no_transport", "No network module is loaded, so no level can be shared.",
                "The module Fluint.Networking.Loopback connects programs on this computer."),
            _ => throw new LevelEditException("several_transports",
                $"Several network modules are loaded, and it is not clear which one to use: {string.Join(", ", transports.Select(transport => transport.GetType().Assembly.GetName().Name).Order())}.",
                "Start Fluint with --disable-module <name> for all but one.")
        };
    }

    private HostSide RequireHost()
    {
        return _host ?? throw new LevelEditException("not_hosting", "You are not sharing a level of your own.", "Use share-host first.");
    }

    private T OnMain<T>(Func<T> action)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        _loop.Start();
        try
        {
            return _dispatcher.Invoke(action);
        }
        catch (LevelEditException)
        {
            _dispatcher.Invoke(StopWhenIdle);
            throw;
        }
    }

    private void StopWhenIdle()
    {
        if (_host == null && _guest == null && !_isJoining)
        {
            _loop.Stop();
            _transport = null;
        }
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
