//
// Secrets.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Secrets;

namespace Fluint.Secrets;

/// <summary>Where a system keeps passwords.</summary>
internal interface IKeyStore
{
    bool Has(string name);

    string? Read(string name);

    void Write(string name, string value);

    void Remove(string name);
}

/// <summary>Applies the rules, and leaves the keeping to the keychain of the system.</summary>
public sealed class Secrets : ISecrets
{
    // Shorter ones could be a part of ordinary words, which Hide would then break.
    private const int Shortest = 8;

    private readonly Lock _gate = new();
    private readonly IInputScript? _inputScript;
    private readonly IKeyStore? _store;
    private readonly HashSet<string> _used = [];

    public Secrets(IInputScript? inputScript = null) : this(OperatingSystem.IsMacOS() ? new MacKeychain("Fluint") : null, inputScript)
    {
    }

    internal Secrets(IKeyStore? store, IInputScript? inputScript)
    {
        _store = store;
        _inputScript = inputScript;
    }

    public string? Unavailable => _store == null ? "Keys cannot be kept on this system yet. For now this works on macOS only." : null;

    public bool Has(string name)
    {
        return _store?.Has(name) == true;
    }

    public void Set(string name, string value)
    {
        RequirePerson("set a key");
        value = value.Trim();
        if (value.Length < Shortest || value.Any(char.IsControl))
        {
            throw new LevelEditException("no_secret", "This does not look like a key.", "Copy all of it, in one line.");
        }

        Store.Write(name, value);
        Remember(value);
    }

    public void Remove(string name)
    {
        RequirePerson("remove a key");
        Store.Remove(name);
    }

    public string? Read(string name)
    {
        RequirePerson("use a key directly");
        var value = Store.Read(name);
        if (value != null)
        {
            Remember(value);
        }

        return value;
    }

    public string Hide(string text)
    {
        lock (_gate)
        {
            foreach (var secret in _used)
            {
                text = text.Replace(secret, "•••", StringComparison.Ordinal);
            }
        }

        return text;
    }

    private IKeyStore Store => _store ?? throw new LevelEditException("not_possible_here", Unavailable!);

    private void Remember(string value)
    {
        lock (_gate)
        {
            _used.Add(value);
        }
    }

    private void RequirePerson(string what)
    {
        if (CommandContext.Current is { Caller.Kind: CommandCallerKind.Agent } || _inputScript is { IsAgentPlaying: true })
        {
            throw new LevelEditException("person_only", $"An agent cannot {what}.", "Ask the person at this computer.");
        }
    }
}
