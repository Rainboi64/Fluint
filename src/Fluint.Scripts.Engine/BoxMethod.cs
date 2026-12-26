//
// BoxMethod.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Fluint.Layer;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Engine;

/// <summary>A box or an event in C#, as its method describes it.</summary>
internal sealed class BoxMethod
{
    private readonly int _main = -1;

    /// <summary>One that cannot be used.</summary>
    private BoxMethod(MethodInfo method, string name, string problem)
    {
        Method = method;
        Problem = problem;
        Inputs = [];
        Outputs = [];
        Info = new ScriptBoxInfo(name, problem, [], [], [], true, true) { Module = method.DeclaringType!.Assembly.GetName().Name };
    }

    private BoxMethod(MethodInfo method, string name, string about, ScriptEventAttribute? asEvent, ScriptBoxAttribute? asBox)
    {
        Method = method;
        Event = asEvent;
        Inputs = [.. method.GetParameters().Where(IsInput).Select(Describe)];
        Gives = asEvent?.Gives is { } gives
            ? method.DeclaringType!.GetMethod(gives, BindingFlags.Public | BindingFlags.Static) ?? throw new ArgumentException($"{method.DeclaringType} has no method {gives}.")
            : null;
        Way = asEvent?.Way is { } way
            ? method.DeclaringType!.GetMethod(way, BindingFlags.Public | BindingFlags.Static) ?? throw new ArgumentException($"{method.DeclaringType} has no method {way}.")
            : null;
        if (asEvent != null && asEvent.Then.Length > 1 != (Way?.ReturnType == typeof(int)))
        {
            throw new ArgumentException($"{method.DeclaringType}.{method.Name} needs a method that says which way it goes, as a whole number.");
        }

        Outputs = asEvent?.Each switch
        {
            ScriptEach.Cell => [new ScriptPin("cell", ScriptTypes.Cell.Name)],
            ScriptEach.Block => [new ScriptPin("block", ScriptTypes.Block.Name)],
            _ => asEvent != null && Gives == null ? [] : OutputsOf(Gives ?? method, asBox?.Output ?? "place")
        };
        _main = asBox == null ? -1 : Array.FindIndex([.. Outputs], pin => pin.Name == asBox.Output);
        var acts = asEvent != null || asBox!.Acts;
        Info = new ScriptBoxInfo(name, about, Inputs, Outputs, asEvent?.Then ?? (acts ? [""] : []), !acts, true)
        {
            IsEvent = asEvent != null, Title = asEvent?.Title ?? asBox?.Title, Words = asEvent?.Words ?? asBox!.Words, Module = method.DeclaringType!.Assembly.GetName().Name
        };
    }

    public MethodInfo Method
    {
        get;
    }

    /// <summary>Why it cannot be used, or null.</summary>
    public string? Problem
    {
        get;
    }

    public ScriptEventAttribute? Event
    {
        get;
    }

    /// <summary>What gives the outputs of an event, or null.</summary>
    public MethodInfo? Gives
    {
        get;
    }

    /// <summary>What says which way an event goes, or null when there is only one.</summary>
    public MethodInfo? Way
    {
        get;
    }

    public ImmutableArray<ScriptInput> Inputs
    {
        get;
    }

    /// <summary>Which output a wire means that does not say from which one it comes, or -1.</summary>
    public int MainOutput => Outputs.Length == 1 ? 0 : _main;

    public ImmutableArray<ScriptPin> Outputs
    {
        get;
    }

    public ScriptBoxInfo Info
    {
        get;
    }

    /// <summary>The boxes there are, by name. Of two with the same name the first by type name counts, on every start the same.</summary>
    public static Dictionary<string, BoxMethod> Find(IEnumerable<IModule> modules)
    {
        var found = new Dictionary<string, BoxMethod>(StringComparer.Ordinal);
        foreach (var type in modules.OfType<IScriptBoxes>().Select(module => module.GetType()).Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var box = method.GetCustomAttribute<ScriptBoxAttribute>();
                var moment = method.GetCustomAttribute<ScriptEventAttribute>();
                if ((box?.Name ?? moment?.Name) is { } name && ScriptOperations.Find(name) == null)
                {
                    found.TryAdd(name, Of(method, name, box?.Description ?? moment!.Description, moment, box));
                }
            }
        }

        return found;
    }

    // One that was written wrongly must not take the others down.
    private static BoxMethod Of(MethodInfo method, string name, string about, ScriptEventAttribute? asEvent, ScriptBoxAttribute? asBox)
    {
        try
        {
            return new BoxMethod(method, name, about, asEvent, asBox);
        }
        catch (ArgumentException exception)
        {
            return new BoxMethod(method, name, exception.Message);
        }
    }

    /// <summary>Whether a parameter is a pin. The others get what the engine has for them.</summary>
    public static bool IsInput(ParameterInfo parameter)
    {
        return parameter.ParameterType != typeof(IScript) && parameter.ParameterType != typeof(ScriptDice) && parameter.ParameterType != typeof(PieceName)
               && parameter.ParameterType != typeof(ScriptClock) && parameter.ParameterType != typeof(ScriptSignal);
    }

    /// <summary>Whether it is the name of a variable that cells have.</summary>
    public static bool IsAllCells(Type type)
    {
        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ScriptCells<>);
    }

    public static string Named(string name)
    {
        return JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
    }

    private static ScriptInput Describe(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        var mark = parameter.GetCustomAttribute<ValueAttribute>();
        var input = new ScriptInput(Named(parameter.Name!), NameOf(type, parameter.Member), mark?.Description ?? "");
        var own = type == typeof(ScriptCell) || type == typeof(ScriptBlock);
        return input with
        {
            IsNeeded = !own && !parameter.HasDefaultValue,
            IsNoneWithoutWire = own && parameter.IsDefined(typeof(NoneWithoutWireAttribute)),
            CanBeNone = own && parameter.HasDefaultValue,
            IsKey = parameter.IsDefined(typeof(KeyNameAttribute)),
            Default = !own && parameter.HasDefaultValue && !type.IsGenericMethodParameter ? DefaultOf(parameter) : null,
            Min = mark == null || double.IsNaN(mark.Min) ? null : mark.Min,
            Max = mark == null || double.IsNaN(mark.Max) ? null : mark.Max,
            Unit = mark?.Unit,
            Step = mark == null || double.IsNaN(mark.Step) ? null : mark.Step,
            Choices = type.IsEnum ? [.. Enum.GetNames(type).Select(Named)] : null
        };
    }

    private static string? DefaultOf(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        return IsAllCells(type) ? "\"\"" // No variable.
            : type.IsEnum ? JsonSerializer.Serialize(Named(Enum.GetName(type, parameter.DefaultValue!)!)) : ScriptTypes.Write(parameter.DefaultValue ?? ScriptTypes.Of(type)!.Nothing);
    }

    private static ImmutableArray<ScriptPin> OutputsOf(MethodInfo method, string only)
    {
        var type = method.ReturnType;
        if (type == typeof(void))
        {
            return [];
        }

        if (type.GetGenericArguments() is not { Length: > 1 } parts || !typeof(ITuple).IsAssignableFrom(type))
        {
            return [new ScriptPin(only, NameOf(type, method))];
        }

        var names = method.ReturnParameter.GetCustomAttribute<TupleElementNamesAttribute>()?.TransformNames;
        return parts.Length > 7 ? throw new ArgumentException($"{method.DeclaringType}.{method.Name} has more than 7 outputs.")
            : [.. parts.Select((part, index) => new ScriptPin(Named(names?[index] ?? throw new ArgumentException($"The outputs of {method.DeclaringType}.{method.Name} need names.")), NameOf(part, method)))];
    }

    private static string NameOf(Type type, MemberInfo method)
    {
        return type.IsGenericMethodParameter ? ScriptInput.Any
            : type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ScriptList<>) && type.GetGenericArguments()[0].IsGenericMethodParameter ? ScriptInput.ListOfAny
            : IsAllCells(type) ? ScriptInput.CellVariable
            : type.IsEnum ? ScriptTypes.Text.Name
            : ScriptTypes.Of(type)?.Name ?? throw new ArgumentException($"{method.DeclaringType}.{method.Name} uses {type.Name}, which is no type of scripts.");
    }
}
