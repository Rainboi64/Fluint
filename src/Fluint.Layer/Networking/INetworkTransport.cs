//
// INetworkTransport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Fluint.Layer.Networking;

/// <summary>
///     Carries messages between two programs. It does not know what is in them, and its user does not know how they travel.
/// </summary>
/// <remarks>
///     <para>
///         The one that comes with Fluint reaches this computer only. <b>One that goes further must bring what that one
///         does not need</b>: encryption, a way to know that it is the right host before anything secret is sent to it, and
///         its own limits for connections from strangers. See <c>docs/articles/networking.md</c>.
///     </para>
///     <para>
///         <b>Several can be loaded.</b> They are a list and not a single module, because the usual rule for two modules
///         with the same task (the first by name wins) could open a port to the world without anybody having asked for it.
///         Whoever uses one has to choose, or to say that it cannot.
///     </para>
///     <para>
///         Messages arrive complete, in the order they were sent, or the connection ends. Whoever opened something ends it.
///         A singleton that keeps something open implements <see cref="Modularity.IModuleUser" />, to say goodbye and
///         close it before the transport is replaced.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface INetworkTransport : IModule
{
    /// <summary>Starts to listen. May throw an <see cref="IOException" />.</summary>
    /// <param name="port">Where, or 0 for any free one.</param>
    INetworkListener Listen(int port);

    /// <summary>Connects to an <see cref="INetworkListener.Address" />. Throws an <see cref="IOException" /> when nobody is there.</summary>
    Task<INetworkConnection> ConnectAsync(string address, CancellationToken cancellation);
}

/// <summary>Waits for others to connect. Dispose it to stop; that does not end the connections.</summary>
public interface INetworkListener : IDisposable
{
    /// <summary>What the other side needs to connect. Without spaces or a slash, so that it can be a part of a longer text.</summary>
    string Address
    {
        get;
    }

    Task<INetworkConnection> AcceptAsync(CancellationToken cancellation);
}

/// <summary>A connection to one other program. Dispose it to end it; that also ends waiting calls.</summary>
public interface INetworkConnection : IDisposable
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
