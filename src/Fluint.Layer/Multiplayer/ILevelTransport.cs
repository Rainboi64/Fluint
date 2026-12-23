//
// ILevelTransport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Fluint.Layer.Multiplayer;

/// <summary>
///     Carries messages between two programs that share a level. It does not know what is in them.
/// </summary>
/// <remarks>
///     <para>
///         The one that comes with Fluint reaches this computer only. <b>One that goes further must bring what that one
///         does not need</b>: encryption, a way for the guest to know that it is the right host before it sends the
///         join code, and its own limits for connections from strangers. See <c>docs/articles/multiplayer.md</c>.
///     </para>
///     <para>Messages arrive complete, in the order they were sent, or the connection ends.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelTransport : IModule
{
    /// <summary>Starts to listen. May throw an <see cref="IOException" />.</summary>
    /// <param name="port">Where, or 0 for any free one.</param>
    ILevelListener Listen(int port);

    /// <summary>Connects to an <see cref="ILevelListener.Address" />. Throws an <see cref="IOException" /> when nobody is there.</summary>
    Task<ILevelConnection> ConnectAsync(string address, CancellationToken cancellation);
}

/// <summary>Waits for others to connect. Dispose it to stop; that does not end the connections.</summary>
public interface ILevelListener : IDisposable
{
    /// <summary>What the other side needs to connect. Without spaces or a slash, because it becomes part of the invitation.</summary>
    string Address
    {
        get;
    }

    Task<ILevelConnection> AcceptAsync(CancellationToken cancellation);
}

/// <summary>A connection to one other program. Dispose it to end it; that also ends waiting calls.</summary>
public interface ILevelConnection : IDisposable
{
    /// <summary>Sends one message. One call at a time.</summary>
    Task SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellation);

    /// <summary>The next message, or null when the other side has ended the connection. One call at a time.</summary>
    /// <param name="longest">
    ///     A message may not be longer than this. The length that a message claims must not decide how much memory is
    ///     taken before the bytes are really there.
    /// </param>
    /// <param name="cancellation">Stops waiting. The connection cannot be used afterwards.</param>
    /// <exception cref="InvalidDataException">The message is too long or stops in the middle.</exception>
    Task<byte[]?> ReceiveAsync(int longest, CancellationToken cancellation);
}
