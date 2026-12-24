//
// SecretsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Secrets;
using Xunit;

namespace Fluint.Secrets.Tests;

public class SecretsTests
{
    private const string Name = "test.key", Value = "not-a-real-key-1234567890";

    private readonly Memory _memory = new();

    [Fact]
    public void ASecretIsKeptReplacedAndForgotten()
    {
        var secrets = new Secrets(_memory, null);
        Assert.Null(secrets.Unavailable);
        Assert.False(secrets.Has(Name));
        Assert.Null(secrets.Read(Name));
        secrets.Set(Name, $" {Value}\n");
        Assert.True(secrets.Has(Name));
        Assert.Equal(Value, secrets.Read(Name));
        secrets.Set(Name, Value + "x");
        Assert.Equal(Value + "x", secrets.Read(Name));
        secrets.Remove(Name);
        Assert.False(secrets.Has(Name));
    }

    [Fact]
    public void WhereItIsNotPossibleItSaysSo()
    {
        var secrets = new Secrets(null, null);
        Assert.Contains("macOS only", secrets.Unavailable);
        Assert.False(secrets.Has(Name));
        var problem = Assert.Throws<LevelEditException>(() => secrets.Set(Name, Value));
        Assert.Equal("not_possible_here", problem.Code);
        Assert.DoesNotContain(Value, problem.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("two lines\nof something")]
    public void NonsenseIsRefusedWithoutRepeatingIt(string value)
    {
        var problem = Assert.Throws<LevelEditException>(() => new Secrets(_memory, null).Set(Name, value));
        Assert.True(value.Length == 0 || !problem.Message.Contains(value));
        Assert.False(_memory.Has(Name));
    }

    [Fact]
    public void AnAgentCanNeitherSetNorSeeOne()
    {
        var secrets = new Secrets(_memory, null);
        secrets.Set(Name, Value);
        using (CommandContext.Enter(new CommandContext(CommandCaller.Agent("agent", "1"), (_, _) => CommandResult.Success, (_, _) => CommandResult.Success)))
        {
            RefusesEverything(secrets);
        }

        // One that plays the mouse and the keyboard.
        RefusesEverything(new Secrets(_memory, DispatchProxy.Create<IInputScript, AgentPlaying>()));
        Assert.Equal(Value, _memory.Read(Name));
    }

    [Fact]
    public void WhatWasUsedIsHiddenInText()
    {
        new Secrets(_memory, null).Set(Name, Value);
        var secrets = new Secrets(_memory, null);
        secrets.Read(Name);
        Assert.Equal("The key ••• is wrong: •••", secrets.Hide($"The key {Value} is wrong: {Value}"));
        Assert.Equal("nothing here", secrets.Hide("nothing here"));
    }

    [Fact]
    public void NoCommandReturnsOrTakesOne()
    {
        var commands = typeof(Secrets).Assembly.GetTypes().Select(type => (Type: type, Command: type.GetCustomAttribute<CommandAttribute>())).Where(entry => entry.Command != null).ToList();
        var (type, command) = Assert.Single(commands);
        Assert.Equal("secret-remove", command!.Name);
        Assert.True(command.Restricted);

        var secrets = new Secrets(_memory, null);
        secrets.Set(Name, Value);
        var result = new SecretRemove(secrets).Run(new SecretRemove.Arguments { Name = Name });
        Assert.Equal(typeof(SecretRemove), type);
        Assert.DoesNotContain(Value, result.ToString());
        Assert.False(secrets.Has(Name));
    }

    /// <summary>
    ///     The real keychain. Only with FLUINT_TEST_KEYCHAIN=1, because it writes an entry of its own into the login keychain for
    ///     a moment. It never looks at any other.
    /// </summary>
    [Fact]
    public void TheKeychainOfThisMacWorks()
    {
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("FLUINT_TEST_KEYCHAIN") != "1")
        {
            return;
        }

        var keychain = new MacKeychain("Fluint test " + Guid.NewGuid());
        try
        {
            Assert.False(keychain.Has(Name));
            Assert.Null(keychain.Read(Name));
            keychain.Remove(Name);
            keychain.Write(Name, Value);
            Assert.True(keychain.Has(Name));
            keychain.Write(Name, "ünï " + Value);
            Assert.Equal("ünï " + Value, keychain.Read(Name));
        }
        finally
        {
            keychain.Remove(Name);
        }

        Assert.False(keychain.Has(Name));
        Assert.Null(keychain.Read(Name));
    }

    private static void RefusesEverything(ISecrets secrets)
    {
        foreach (var attempt in new Action[] { () => secrets.Read(Name), () => secrets.Set(Name, "another-key-1234"), () => secrets.Remove(Name) })
        {
            var problem = Assert.Throws<LevelEditException>(attempt);
            Assert.Equal("person_only", problem.Code);
            Assert.DoesNotContain(Value, problem.ToString());
        }
    }

    public class AgentPlaying : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == "get_" + nameof(IInputScript.IsAgentPlaying) ? true : null;
        }
    }

    private sealed class Memory : IKeyStore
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
}
