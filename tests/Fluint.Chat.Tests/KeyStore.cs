//
// KeyStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Secrets;

namespace Fluint.Chat.Tests;

/// <summary>Instead of the keychain of whoever runs the tests.</summary>
internal sealed class KeyStore : IKeyStore
{
    private readonly Dictionary<string, string> _entries = [];

    public bool Has(string name)
    {
        return _entries.ContainsKey(name);
    }

    public string? Read(string name)
    {
        return _entries.GetValueOrDefault(name);
    }

    public void Write(string name, string value)
    {
        _entries[name] = value;
    }

    public void Remove(string name)
    {
        _entries.Remove(name);
    }
}
