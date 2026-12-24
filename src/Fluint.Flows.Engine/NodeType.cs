//
// NodeType.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Fluint.Layer;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;

namespace Fluint.Flows.Engine;

/// <summary>What the attributes on a C# box say.</summary>
internal sealed class NodeType
{
    private readonly Type? _settings;

    private NodeType(IFlowNode node, FlowNodeAttribute attribute)
    {
        Node = node;
        var type = node.GetType();
        for (var current = type; current != null && _settings == null; current = current.BaseType)
        {
            _settings = current.IsGenericType && current.GetGenericTypeDefinition() == typeof(FlowNode<>) ? current.GetGenericArguments()[0] : null;
        }

        var ports = type.GetCustomAttributes<FlowPortAttribute>(false).OrderBy(port => port.Line).ToList();
        Inputs = [.. ports.OfType<IFlowInAttribute>().Select(port => DescribePort((FlowPortAttribute)port) with { Everything = port.Everything, When = port.When })];
        Outputs = [.. ports.OfType<IFlowOutAttribute>().Select(port => DescribePort((FlowPortAttribute)port) with { Later = port.Later })];
        Reach = type.GetCustomAttribute<ReachAttribute>(false);
        ChangesLevel = type.IsDefined(typeof(ChangesLevelAttribute), false);
        Grows = type.IsDefined(typeof(GrowsAttribute), false);
        RunsOnce = type.IsDefined(typeof(RunsOnceAttribute), false);
        Settings = _settings == null ? [] : [.. Properties().Select(property => Describe(property, Activator.CreateInstance(_settings)!))];
        Info = new FlowNodeInfo(attribute.Name, attribute.Description, Inputs, Outputs, Settings, Reach != null, ChangesLevel, false);

        static FlowPort DescribePort(FlowPortAttribute port)
        {
            return new FlowPort(port.Name, port.Kind, port.Description);
        }
    }

    public IFlowNode Node
    {
        get;
    }

    public FlowNodeInfo Info
    {
        get;
    }

    public FlowPort[] Inputs
    {
        get;
    }

    public FlowPort[] Outputs
    {
        get;
    }

    public FlowSetting[] Settings
    {
        get;
    }

    public ReachAttribute? Reach
    {
        get;
    }

    public bool ChangesLevel
    {
        get;
    }

    public bool Grows
    {
        get;
    }

    public bool RunsOnce
    {
        get;
    }

    /// <summary>The boxes there are, by name. Of two with the same name the first by type name counts, on every start the same.</summary>
    public static Dictionary<string, NodeType> Find(IEnumerable<IModule> modules)
    {
        var found = new Dictionary<string, NodeType>(StringComparer.Ordinal);
        foreach (var node in modules.OfType<IFlowNode>().OrderBy(node => node.GetType().FullName, StringComparer.Ordinal))
        {
            if (node.GetType().GetCustomAttribute<FlowNodeAttribute>(false) is { } attribute)
            {
                found.TryAdd(attribute.Name, new NodeType(node, attribute));
            }
        }

        return found;
    }

    /// <summary>Makes the settings of one box and says what is wrong with them.</summary>
    /// <remarks>
    ///     By hand and not with a JSON library: those remember every type they have seen, and the type of a module that is
    ///     replaced could then never leave the memory.
    /// </remarks>
    public object Read(PropertyMap values, Action<string, string?> problem)
    {
        if (_settings == null)
        {
            if (values.Count > 0)
            {
                problem($"\"{Info.Name}\" has no settings.", null);
            }

            return this;
        }

        var settings = Activator.CreateInstance(_settings)!;
        var properties = Properties().ToDictionary(NameOf);
        foreach (var (name, json) in values)
        {
            if (!properties.TryGetValue(name, out var property))
            {
                problem($"\"{Info.Name}\" has no setting \"{name}\".", properties.Count == 0 ? null : $"It has {string.Join(", ", Settings.Select(setting => setting.Name))}.");
                continue;
            }

            var setting = Settings.First(setting => setting.Name == name);
            if (ToValue(json, property.PropertyType) is not { } value)
            {
                problem($"The setting \"{name}\" cannot be {json}.", $"It has to be {Expected(setting)}.");
                continue;
            }

            if (value is double or int && Convert.ToDouble(value, CultureInfo.InvariantCulture) is var number && (number < setting.Minimum || number > setting.Maximum))
            {
                problem($"The setting \"{name}\" cannot be {json}.", $"It has to be {Expected(setting)}.");
                continue;
            }

            property.SetValue(settings, value);
        }

        return settings;
    }

    /// <summary>How far the box looks with these settings.</summary>
    public double ReachWith(object settings)
    {
        return Reach?.Setting is { } name
            ? Convert.ToDouble(settings.GetType().GetProperty(name)!.GetValue(settings), CultureInfo.InvariantCulture)
            : Reach?.Distance ?? double.PositiveInfinity;
    }

    /// <summary>What a setting has now, for example which layer.</summary>
    public string? TextOf(object settings, string setting)
    {
        return Properties().First(property => NameOf(property) == setting).GetValue(settings) as string;
    }

    private static string NameOf(PropertyInfo property)
    {
        return JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name);
    }

    private static string NameOf(object choice)
    {
        return JsonNamingPolicy.SnakeCaseLower.ConvertName(choice.ToString()!);
    }

    private static string Expected(FlowSetting setting)
    {
        var kind = setting.Type switch
        {
            FlowSettingType.Number => "a number",
            FlowSettingType.Whole => "a whole number",
            FlowSettingType.Truth => "true or false",
            FlowSettingType.Choice => string.Join(", ", setting.Choices!.Select(choice => $"\"{choice}\"")),
            _ => "a text"
        };
        return kind + (setting.Minimum is { } least ? string.Create(CultureInfo.InvariantCulture, $", at least {least}") : "")
                    + (setting.Maximum is { } most ? string.Create(CultureInfo.InvariantCulture, $", at most {most}") : "");
    }

    private static object? ToValue(string json, Type type)
    {
        using var document = JsonDocument.Parse(json);
        var value = document.RootElement;
        return value.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False when type == typeof(bool) => value.GetBoolean(),
            JsonValueKind.Number when type == typeof(double) && value.TryGetDouble(out var number) && double.IsFinite(number) => number,
            JsonValueKind.Number when type == typeof(int) && value.TryGetInt32(out var whole) => whole,
            JsonValueKind.String when type == typeof(string) => value.GetString(),
            JsonValueKind.String when type.IsEnum => Enum.GetValues(type).Cast<object>().FirstOrDefault(choice => NameOf(choice) == value.GetString()),
            _ => null
        };
    }

    private static FlowSetting Describe(PropertyInfo property, object defaults)
    {
        var attribute = property.GetCustomAttribute<SettingAttribute>()!;
        var type = property.PropertyType;
        var value = property.GetValue(defaults);
        return new FlowSetting(NameOf(property),
            type == typeof(double) ? FlowSettingType.Number
            : type == typeof(int) ? FlowSettingType.Whole
            : type == typeof(bool) ? FlowSettingType.Truth
            : type.IsEnum ? FlowSettingType.Choice
            : type != typeof(string) ? throw new InvalidOperationException($"{property.DeclaringType}.{property.Name} is a {type.Name}, which a setting cannot be.")
            : attribute.Layer ? FlowSettingType.Layer : FlowSettingType.Text,
            value switch
            {
                double number => JsonSerializer.Serialize(number),
                int whole => JsonSerializer.Serialize(whole),
                bool truth => truth ? "true" : "false",
                string text => JsonSerializer.Serialize(text),
                null => "\"\"",
                _ => JsonSerializer.Serialize(NameOf(value))
            },
            attribute.Description, OrNull(attribute.Minimum), OrNull(attribute.Maximum),
            type.IsEnum ? [.. Enum.GetValues(type).Cast<object>().Select(NameOf)] : null);

        static double? OrNull(double number)
        {
            return double.IsNaN(number) ? null : number;
        }
    }

    private IEnumerable<PropertyInfo> Properties()
    {
        return _settings!.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property.IsDefined(typeof(SettingAttribute)))
            .OrderBy(property => property.GetCustomAttribute<SettingAttribute>()!.Line);
    }
}
