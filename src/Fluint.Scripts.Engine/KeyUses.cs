//
// KeyUses.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>Which keys a script listens to, found out without running it. It keeps nothing that belongs to a module.</summary>
/// <param name="Names">Those that are written in it.</param>
/// <param name="Settings">The settings that name one, with what each is when nobody sets it.</param>
/// <param name="Listens">Whether it wants to be taken over at all. One can listen without a key that is known before.</param>
internal sealed record KeyUses(ImmutableArray<string> Names, ImmutableArray<(string Name, string Default)> Settings, bool Listens)
{
    public static readonly KeyUses None = new([], [], false);

    // People read them in this order. All others come after these, by their names.
    private static readonly Key[] Order = [Key.W, Key.S, Key.A, Key.D, Key.Up, Key.Down, Key.Left, Key.Right, Key.Q, Key.E, Key.Space];

    public static KeyUses Of(CheckedScript script)
    {
        var (names, settings) = (new HashSet<string>(), new HashSet<(string, string)>());
        var listens = false;
        foreach (var one in script.Events)
        {
            listens |= one.On is ScriptSignal.Key or ScriptSignal.TakenOver or ScriptSignal.GivenBack;
            Look(one.Needs, one.Body);
        }

        foreach (var body in script.Events.Select(one => one.Body).Concat(script.Functions.Select(function => function.Body)))
        {
            foreach (var box in body.Boxes)
            {
                Look(box.Inputs, body);
            }
        }

        return new KeyUses([.. names], [.. settings], listens || names.Count + settings.Count > 0);

        void Look(IEnumerable<CheckedInput> inputs, CheckedBody body)
        {
            foreach (var input in inputs.Where(input => input.IsKey))
            {
                listens = true;
                if (input.Value is CheckedValue.Typed { Value: string name })
                {
                    names.Add(name);
                }
                else if (input.Value is CheckedValue.Wire wire && body.Boxes[wire.Box] is { Kind: CheckedKind.Get } box && script.Variables[box.Variable] is { Default: string usual } variable)
                {
                    settings.Add((variable.Name, usual));
                }
            }
        }
    }

    /// <summary>The keys with these settings.</summary>
    public IEnumerable<Key> With(PropertyMap set)
    {
        foreach (var name in Names.Concat(Settings.Select(setting => set[setting.Name] is { } json && ScriptTypes.Read(ScriptTypes.Text, json) is string own ? own : setting.Default)))
        {
            if (KeyNames.TryParse(name, out var key))
            {
                yield return key;
            }
        }
    }

    public static ImmutableArray<Key> Sorted(IEnumerable<Key> keys)
    {
        return [.. keys.Distinct().OrderBy(key => Array.IndexOf(Order, key) is >= 0 and var at ? at : Order.Length).ThenBy(KeyNames.Of, StringComparer.Ordinal)];
    }
}
