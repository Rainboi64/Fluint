//
// IChatAgent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Fluint.Layer.Chat;

/// <summary>An AI that can answer in the chat. Every loaded module with one can be chosen there.</summary>
/// <remarks>
///     <see cref="Answer" /> is called once for every message, never on the main thread, and for several chats at the same
///     time. So keep nothing about a chat in the module: everything it needs is in the <see cref="IAnswer" />.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IChatAgent : IModule
{
    /// <summary>What people choose, for example <c>Claude</c>. It is also in the saved chats, so keep it the same.</summary>
    string Name
    {
        get;
    }

    /// <summary>The models to offer, the usual one first. Empty when there is nothing to choose.</summary>
    IReadOnlyList<string> Models => [];

    /// <summary>Answers one message. The answer is complete when the task is.</summary>
    /// <param name="answer">What was asked, and where the answer goes.</param>
    /// <param name="stop">
    ///     The person pressed Stop, or the module is about to be replaced. End soon; what was written stays. After two
    ///     seconds the chat goes on without waiting, and nothing the module still does is accepted.
    /// </param>
    /// <exception cref="ChatException">Tells the person what is wrong. Of any other exception they see the message as well.</exception>
    Task Answer(IAnswer answer, CancellationToken stop);
}
