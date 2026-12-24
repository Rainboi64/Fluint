//
// ISecrets.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Levels;

namespace Fluint.Layer.Secrets;

/// <summary>
///     Keeps things like API keys where the system keeps passwords: never in a project, the settings, a log or the state that a
///     module hands over.
/// </summary>
/// <remarks>
///     <para>
///         <b>Agents</b> can neither set nor see a secret: every member except <see cref="Has" />, <see cref="Unavailable" /> and
///         <see cref="Hide" /> refuses while an agent's command is running or an agent plays scripted input. No command returns a
///         secret, to anybody. Never add one.
///     </para>
///     <para>Any thread may call any member.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ISecrets : IModule
{
    /// <summary>Why nothing can be kept on this computer, in plain words, or null when it can.</summary>
    string? Unavailable
    {
        get;
    }

    /// <summary>Whether there is a secret with this name. Quick, and never asks the person anything.</summary>
    /// <param name="name">Begin it with the module, for example <c>claude.api-key</c>.</param>
    bool Has(string name);

    /// <summary>Keeps a secret, in place of the one that had this name. Only for what a person typed.</summary>
    /// <exception cref="LevelEditException">It cannot be kept. The message never contains it.</exception>
    void Set(string name, string value);

    /// <summary>Forgets a secret. Nothing happens when there is none.</summary>
    /// <exception cref="LevelEditException">The system refused.</exception>
    void Remove(string name);

    /// <summary>
    ///     A secret, or null when there is none. For the module that needs it, at the moment it needs it: do not keep the value.
    ///     The system may ask the person first, so never call it on the main thread.
    /// </summary>
    /// <exception cref="LevelEditException">The person or the system refused.</exception>
    string? Read(string name);

    /// <summary>
    ///     A text without the secrets that were used since the program started: dots are in their place. For text from outside
    ///     that will be shown or saved, such as an error message of a server.
    /// </summary>
    string Hide(string text);
}
