//
// NodeShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.UI.Nodes;

/// <summary>How large a box is, and where its pins are, from its upper left corner.</summary>
/// <remarks>
///     It needs no screen, so that a command which puts boxes in order, a test, and the drawing agree. That is why the width of a text is only about
///     right: the drawing makes a text a little smaller that does not fit.
/// </remarks>
public sealed class NodeShape
{
    public const float TitleHeight = 24;
    public const float RowHeight = 22;
    public const float PillHeight = 26;
    public const float TextSize = 12;

    /// <summary>Between the edge and a text.</summary>
    public const float Margin = 9;

    private const float PillMargin = 13;
    private const float Least = 80;
    private const float Gap = 12;

    /// <summary>How far a value is from its label, and how much wider its plate is than its text on each side.</summary>
    public const float PlateGap = 6;

    public const float PlateMargin = 6;
    private const float WidestValue = 150;

    private NodeShape(NodeBox box, Func<NodeEnd, bool> isWired)
    {
        Box = box;
        Inputs = [.. box.Inputs.Where(pin => !pin.IsQuiet || isWired(new NodeEnd(box.Id, pin.Id, false)))];
        Outputs = [.. box.Outputs.Where(pin => !pin.IsQuiet || isWired(new NodeEnd(box.Id, pin.Id, true)))];
        HasValue = [.. Inputs.Select(pin => pin.Value != null && !isWired(new NodeEnd(box.Id, pin.Id, false)))];
        var rows = Math.Max(Inputs.Length, Outputs.Length);
        if (box.Look == NodeLook.Pill)
        {
            Size = new Vector2(Even(WidthOf(box.Title) + 2 * PillMargin), PillHeight * Math.Max(rows, 1));
            return;
        }

        var width = Math.Max(Least, WidthOf(box.Title) * 1.05f + 2 * Margin);
        for (var i = 0; i < rows; i++)
        {
            var left = i < Inputs.Length ? WidthOf(Inputs[i].Label) + (HasValue[i] ? PlateWidth(Inputs[i]) + (Inputs[i].Label.Length > 0 ? PlateGap : 0) : 0) : 0;
            var right = i < Outputs.Length ? WidthOf(Outputs[i].Label) : 0;
            width = Math.Max(width, 2 * Margin + left + right + (left > 0 && right > 0 ? Gap : 0));
        }

        Size = new Vector2(Even(width), TitleHeight + rows * RowHeight);
    }

    public NodeBox Box
    {
        get;
    }

    /// <summary>Those that are shown.</summary>
    public NodePin[] Inputs
    {
        get;
    }

    public NodePin[] Outputs
    {
        get;
    }

    /// <summary>For every input that is shown, whether its value is too.</summary>
    public bool[] HasValue
    {
        get;
    }

    public Vector2 Size
    {
        get;
    }

    /// <summary>The middle of a pin on the left edge.</summary>
    public Vector2 InputAt(int index)
    {
        return new Vector2(0, RowAt(index));
    }

    /// <summary>The middle of a pin on the right edge.</summary>
    public Vector2 OutputAt(int index)
    {
        return new Vector2(Size.X, RowAt(index));
    }

    /// <summary>The middle of a pin, or null when it is not there or not shown.</summary>
    public Vector2? PlaceOf(NodeEnd end)
    {
        var index = Array.FindIndex(end.IsOutput ? Outputs : Inputs, pin => pin.Id == end.Pin);
        return index < 0 ? null : end.IsOutput ? OutputAt(index) : InputAt(index);
    }

    /// <summary>The plate with the value of an input.</summary>
    public (Vector2 From, Vector2 To) PlateOf(int input)
    {
        var pin = Inputs[input];
        var left = Margin + (pin.Label.Length > 0 ? WidthOf(pin.Label) + PlateGap : 0);
        var middle = RowAt(input);
        return (new Vector2(left, middle - 8), new Vector2(left + PlateWidth(pin), middle + 8));
    }

    /// <summary>A value as it is written on a box.</summary>
    public static string TextOf(NodePin pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        if ((pin.Json ?? pin.Value?.Default) is not { } json || json == "null")
        {
            return "–";
        }

        var text = PanelValues.TextOf(json);
        text = pin.Value?.Unit is { Length: > 0 } unit ? unit == "°" ? text + unit : $"{text} {unit}" : text;
        return text.Length == 0 ? "–" : text.Length > 24 ? text[..23] + "…" : text;
    }

    /// <summary>About how wide a text is.</summary>
    public static float WidthOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var width = 0f;
        foreach (var letter in text)
        {
            width += letter switch
            {
                'i' or 'l' or 'j' or '.' or ',' or ':' or ';' or '|' or '!' or '\'' => 0.27f,
                't' or 'f' or 'r' or ' ' or '(' or ')' or '[' or ']' or '-' => 0.37f,
                'm' or 'w' or 'M' or 'W' or '@' or '%' => 0.88f,
                >= 'A' and <= 'Z' => 0.67f,
                _ => 0.58f
            };
        }

        return width * TextSize;
    }

    /// <summary>The shapes of all boxes.</summary>
    public static Dictionary<string, NodeShape> Of(NodeGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var wired = graph.Wires.SelectMany(wire => new[] { wire.From, wire.To }).ToHashSet();
        return graph.Boxes.ToDictionary(box => box.Id, box => new NodeShape(box, wired.Contains), StringComparer.Ordinal);
    }

    private float RowAt(int index)
    {
        return Box.Look == NodeLook.Pill ? (index + 0.5f) * PillHeight : TitleHeight + (index + 0.5f) * RowHeight;
    }

    private static float PlateWidth(NodePin pin)
    {
        return Math.Min(Math.Max(WidthOf(TextOf(pin)), 14) + 2 * PlateMargin, WidestValue);
    }

    private static float Even(float width)
    {
        return MathF.Ceiling(width / 2) * 2;
    }
}
