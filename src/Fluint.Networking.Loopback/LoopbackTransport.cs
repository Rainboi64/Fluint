//
// LoopbackTransport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Networking;

namespace Fluint.Networking.Loopback;

/// <summary>
///     Connects two programs on this computer, over TCP. Nothing is encrypted, so it listens on 127.0.0.1 only and
///     connects to nothing else: what is sent never reaches a network.
/// </summary>
/// <remarks>Every message starts with its length in four bytes, the largest first.</remarks>
public sealed class LoopbackTransport : INetworkTransport
{
    public INetworkListener Listen(int port)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        try
        {
            listener.Start(16);
            return new Listener(listener);
        }
        catch (SocketException exception)
        {
            listener.Dispose();
            throw new IOException($"Port {port} cannot be used: {exception.Message}", exception);
        }
    }

    public async Task<INetworkConnection> ConnectAsync(string address, CancellationToken cancellation)
    {
        if (!IPEndPoint.TryParse(address, out var endpoint) || !endpoint.Address.Equals(IPAddress.Loopback) || endpoint.Port == 0)
        {
            throw new IOException($"\"{address}\" is not on this computer. Other computers cannot be reached yet.");
        }

        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(endpoint, cancellation).ConfigureAwait(false);
            return new TcpConnection(client);
        }
        catch (Exception exception)
        {
            client.Dispose();
            throw exception is SocketException ? new IOException($"Nobody answers at {address}.", exception) : exception;
        }
    }

    private sealed class Listener(TcpListener listener) : INetworkListener
    {
        public string Address
        {
            get;
        } = listener.LocalEndpoint.ToString()!;

        public async Task<INetworkConnection> AcceptAsync(CancellationToken cancellation)
        {
            return new TcpConnection(await listener.AcceptTcpClientAsync(cancellation).ConfigureAwait(false));
        }

        public void Dispose()
        {
            listener.Dispose();
        }
    }

    private sealed class TcpConnection : INetworkConnection
    {
        private const int HeaderLength = 4;
        private const int FirstPiece = 64 << 10;

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;

        public TcpConnection(TcpClient client)
        {
            _client = client;
            _client.NoDelay = true; // A drag should be seen now, not when there is enough to fill a packet.
            _stream = client.GetStream();
        }

        public async Task SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellation)
        {
            var bytes = new byte[HeaderLength + message.Length];
            BinaryPrimitives.WriteInt32BigEndian(bytes, message.Length);
            message.CopyTo(bytes.AsMemory(HeaderLength));
            await _stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
        }

        public async Task<byte[]?> ReceiveAsync(int longest, CancellationToken cancellation)
        {
            var header = new byte[HeaderLength];
            var found = await _stream.ReadAtLeastAsync(header, HeaderLength, false, cancellation).ConfigureAwait(false);
            if (found == 0)
            {
                return null;
            }

            var length = BinaryPrimitives.ReadInt32BigEndian(header);
            if (found < HeaderLength || length <= 0 || length > longest)
            {
                throw new InvalidDataException(found < HeaderLength ? "It stopped in the middle." : $"It is {(uint)length} bytes long.");
            }

            // Whoever claims to send much gets the memory only when the bytes are here.
            var bytes = new byte[Math.Min(length, FirstPiece)];
            var read = 0;
            while (read < length)
            {
                if (read == bytes.Length)
                {
                    Array.Resize(ref bytes, (int)Math.Min(length, bytes.Length * 2L));
                }

                var count = await _stream.ReadAsync(bytes.AsMemory(read), cancellation).ConfigureAwait(false);
                if (count == 0)
                {
                    throw new InvalidDataException("It stopped in the middle.");
                }

                read += count;
            }

            return bytes;
        }

        public void Dispose()
        {
            _client.Dispose();
        }
    }
}
