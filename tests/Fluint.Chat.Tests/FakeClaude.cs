//
// FakeClaude.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fluint.Chat.Tests;

/// <summary>A server on this computer that talks like the API of Claude. Nothing in these tests leaves the computer.</summary>
internal sealed class FakeClaude : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly ConcurrentQueue<Func<Reply, Task>> _replies = [];

    public FakeClaude()
    {
        using (var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            Address = $"http://127.0.0.1:{((IPEndPoint)free.LocalEndpoint).Port}";
        }

        _listener.Prefixes.Add(Address + "/");
        _listener.Start();
        _ = Serve();
    }

    public string Address { get; }

    public ConcurrentQueue<(string Headers, JsonNode Body)> Requests { get; } = [];

    public FakeClaude Then(Func<Reply, Task> reply)
    {
        _replies.Enqueue(reply);
        return this;
    }

    public void Dispose()
    {
        _listener.Close();
    }

    private async Task Serve()
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                using var reader = new StreamReader(context.Request.InputStream);
                var body = await reader.ReadToEndAsync();
                Requests.Enqueue((context.Request.Headers.ToString()!, JsonNode.Parse(body.Length == 0 ? "{}" : body)!));
                try
                {
                    await (_replies.TryDequeue(out var reply) ? reply(new Reply(context.Response)) : new Reply(context.Response).Error(500, "nothing prepared"));
                    context.Response.Close();
                }
                catch (Exception exception) when (exception is HttpListenerException or IOException or ObjectDisposedException)
                {
                    // The other side is gone.
                }
            });
        }
    }

    internal sealed class Reply(HttpListenerResponse response)
    {
        private int _block;

        public async Task Error(int status, string message)
        {
            response.StatusCode = status;
            response.ContentType = "application/json";
            await Send(JsonSerializer.Serialize(new { type = "error", error = new { type = "some_error", message } }));
        }

        public void Redirect(string address)
        {
            response.StatusCode = 307;
            response.RedirectLocation = address;
        }

        public async Task Begin(int input = 1000, int write = 0, int read = 0)
        {
            response.ContentType = "text/event-stream";
            response.SendChunked = true;
            await Event("message_start", new
            {
                type = "message_start",
                message = new
                {
                    id = "msg_1", type = "message", role = "assistant", model = "claude-opus-5-6", content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null,
                    usage = new { input_tokens = input, cache_creation_input_tokens = write, cache_read_input_tokens = read, output_tokens = 0 }
                }
            });
        }

        public async Task Block(object block, params object[] deltas)
        {
            await Event("content_block_start", new { type = "content_block_start", index = _block, content_block = block });
            foreach (var delta in deltas)
            {
                await Event("content_block_delta", new { type = "content_block_delta", index = _block, delta });
            }

            await Event("content_block_stop", new { type = "content_block_stop", index = _block++ });
        }

        public Task Text(params string[] parts)
        {
            return Block(new { type = "text", text = "" }, parts.Select(object (part) => new { type = "text_delta", text = part }).ToArray());
        }

        public Task Thought(string signature)
        {
            return Block(new { type = "thinking", thinking = "", signature = "" }, new { type = "signature_delta", signature });
        }

        /// <summary>A call that is written piece by piece. What is returned ends it.</summary>
        public async Task<Func<Task>> Writes(string id, string name, params string[] parts)
        {
            await Event("content_block_start", new { type = "content_block_start", index = _block, content_block = new { type = "tool_use", id, name, input = new { } } });
            foreach (var part in parts)
            {
                await Event("content_block_delta", new { type = "content_block_delta", index = _block, delta = new { type = "input_json_delta", partial_json = part } });
            }

            return () => Event("content_block_stop", new { type = "content_block_stop", index = _block++ });
        }

        public Task Tool(string id, string name, string input)
        {
            return Block(new { type = "tool_use", id, name, input = new { } }, new { type = "input_json_delta", partial_json = input });
        }

        public async Task End(string reason = "end_turn", int output = 100)
        {
            await Event("message_delta", new { type = "message_delta", delta = new { stop_reason = reason, stop_sequence = (string?)null }, usage = new { output_tokens = output } });
            await Event("message_stop", new { type = "message_stop" });
        }

        public Task Event(string name, object data)
        {
            return Send($"event: {name}\ndata: {JsonSerializer.Serialize(data)}\n\n");
        }

        private async Task Send(string text)
        {
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text));
            await response.OutputStream.FlushAsync();
        }
    }
}
