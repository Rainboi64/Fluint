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
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Playing;

/// <summary>What the attributes on a C# box say.</summary>
internal sealed class NodeType
{
    /// <summary>What <see cref="ValueAttribute.ChoicesFrom" /> says for a layer of the grid.</summary>
    public const string Layer = "layer";

    private readonly DescribedValues? _values;

    private NodeType(IFlowNode node, FlowNodeAttribute attribute)
    {
        Node = node;
        var type = node.GetType();
        for (var current = type; current != null && _values == null; current = current.BaseType)
        {
            _values = current.IsGenericType && current.GetGenericTypeDefinition() == typeof(FlowNode<>) ? DescribedValues.Of(current.GetGenericArguments()[0]) : null;
        }

        var ports = type.GetCustomAttributes<FlowPortAttribute>(false).OrderBy(port => port.Line).ToList();
        Inputs = [.. ports.OfType<IFlowInAttribute>().Select(port => DescribePort((FlowPortAttribute)port) with { Everything = port.Everything, When = port.When })];
        Outputs = [.. ports.OfType<IFlowOutAttribute>().Select(port => DescribePort((FlowPortAttribute)port) with { Later = port.Later })];
        Reach = type.GetCustomAttribute<ReachAttribute>(false);
        ChangesLevel = type.IsDefined(typeof(ChangesLevelAttribute), false);
        Grows = type.IsDefined(typeof(GrowsAttribute), false);
        RunsOnce = type.IsDefined(typeof(RunsOnceAttribute), false);
        Settings = _values?.Values ?? [];
        Info = new FlowNodeInfo(attribute.Name, attribute.Description, Inputs, Outputs, Settings, Reach != null, ChangesLevel, false) { Module = type.Assembly.GetName().Name, Grows = Grows };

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

    public IReadOnlyList<ValueInfo> Settings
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
    public object Read(PropertyMap values, Action<string, string?> problem)
    {
        if (_values == null)
        {
            if (values.Count > 0)
            {
                problem($"\"{Info.Name}\" has no settings.", null);
            }

            return this;
        }

        var settings = _values.CreateDefault();
        foreach (var (name, json) in values)
        {
            if (_values.Find(name) is not { } setting)
            {
                problem($"\"{Info.Name}\" has no setting \"{name}\".", Settings.Count == 0 ? null : $"It has {string.Join(", ", Settings.Select(known => known.Name))}.");
                continue;
            }

            using var value = JsonDocument.Parse(json);
            if (_values.Set(settings, name, value.RootElement) != null)
            {
                problem($"The setting \"{name}\" cannot be {json}.", $"It has to be {setting.Expected}.");
            }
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
        return _values?.Get(settings, setting) is { } json ? JsonSerializer.Deserialize<string>(json) : null;
    }
}
