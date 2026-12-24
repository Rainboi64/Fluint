//
// Shelf.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Fluint.Layer.Storage;

namespace Fluint.Commander.Tests;

/// <summary>What two pretend sources have, and what was chosen of it.</summary>
public sealed class Shelf
{
    public List<string> Names { get; set; } = [];

    /// <summary>Instead of searching the names.</summary>
    public Func<FindRequest, IReadOnlyList<Found>>? Search { get; set; }

    public Func<Found, FoundChoice, Task<FoundOutcome>> OnChoose { get; set; } = (_, _) => FoundOutcome.Done;

    public ConcurrentQueue<(string Id, FoundChoice Choice)> Chosen { get; } = [];

    /// <summary>What the second source has. It throws when this is null.</summary>
    public List<string>? Others { get; set; } = [];
}

public sealed class ShelfSource(Shelf shelf) : IFindSource
{
    private (List<string> Names, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

    public string Id => "shelf";

    public string Title => "Shelf";

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        if (shelf.Search is { } search)
        {
            return search;
        }

        if (_seen?.Names != shelf.Names)
        {
            var names = shelf.Names;
            _seen = (names, request => request.Best(names, name => name, name => (name, null), (name, match) => new Found(name, name, match.Score) { Marked = match.Marked }));
        }

        return _seen!.Value.Look;
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        shelf.Chosen.Enqueue((found.Id, choice));
        return shelf.OnChoose(found, choice);
    }
}

public sealed class OtherSource(Shelf shelf) : IFindSource
{
    public string Id => "other";

    public string Title => "Others";

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        var names = shelf.Others ?? throw new InvalidOperationException("the other shelf fell over");
        return request => request.Best(names, name => name, name => (name, null), (name, match) => new Found(name, name, match.Score));
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        return FoundOutcome.Done;
    }
}

public enum Shade
{
    Light,
    Dark
}

[Command("paint-room", "Paints a room.", Access = CommandAccess.Write)]
public sealed class PaintRoom(Shelf shelf) : Command<PaintRoom.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        shelf.Chosen.Enqueue(($"{arguments.Room} {arguments.Coats} {arguments.Shade} {arguments.Note}".TrimEnd(), new FoundChoice(CommandContext.Current.Caller, new Dictionary<string, string>())));
        return arguments.Room == "cellar" ? CommandResult.Error("The cellar is wet.") : CommandResult.Ok(null, $"Painted {arguments.Room}.");
    }

    public sealed class Arguments
    {
        [Parameter("Which one.")]
        public required string Room { get; init; }

        [Parameter("How often.", Minimum = 1, Maximum = 5)]
        public required int Coats { get; init; }

        [Parameter("How bright.")]
        public required Shade Shade { get; init; }

        [Parameter("For later.")]
        public string? Note { get; init; }
    }
}

[Command("burn-house", "Burns everything. Nothing is left.", Access = CommandAccess.Dangerous)]
public sealed class BurnHouse(Shelf shelf) : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        shelf.Chosen.Enqueue(("burned", new FoundChoice(CommandContext.Current.Caller, new Dictionary<string, string>())));
        return CommandResult.Ok(null, "All gone.");
    }
}

[Command("fall-over", "Fails.", Access = CommandAccess.Write)]
public sealed class FallOver : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        throw new InvalidOperationException("the floor is not there");
    }
}

/// <summary>Keeps settings in the memory of the test.</summary>
public class Memory : DispatchProxy
{
    public static IApplicationStorage New()
    {
        return Create<IApplicationStorage, Memory>();
    }

    private readonly Dictionary<(string, string), JsonElement> _values = [];
    private object? _state;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_State":
                return _state ??= Below(method.ReturnType);
            case "Set":
                _values[((string)args![0]!, (string)args[1]!)] = JsonSerializer.SerializeToElement(args[2]);
                return null;
            case "TryGet":
                var has = _values.TryGetValue(((string)args![0]!, (string)args[1]!), out var value);
                args[2] = value;
                return has;
            default:
                return null;
        }
    }

    private object Below(Type type)
    {
        var below = typeof(DispatchProxy).GetMethods().Single(method => method.Name == "Create" && method.GetGenericArguments().Length == 2)
            .MakeGenericMethod(type, typeof(Memory)).Invoke(null, null)!;
        ((Memory)below)._state = null;
        return below;
    }
}

/// <summary>No key was ever typed in.</summary>
public sealed class NoKeys : Layer.Secrets.ISecrets
{
    public string? Unavailable => null;

    public bool Has(string name)
    {
        return false;
    }

    public void Set(string name, string value)
    {
    }

    public void Remove(string name)
    {
    }

    public string? Read(string name)
    {
        return null;
    }

    public string Hide(string text)
    {
        return text;
    }
}
