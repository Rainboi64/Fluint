//
// NodeBoard.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.UI.Base.Panels.Nodes;

/// <summary>One drawing of boxes in one panel, from frame to frame.</summary>
/// <remarks>It is made of the controls that every panel has: a canvas, and a field or a menu on it for the value that is typed.</remarks>
internal sealed class NodeBoard
{
    private readonly NodeHand _hand;
    private readonly NodePainter _painter;
    private readonly NodeSheet _sheet = new();

    public NodeBoard(ILocalizationManager texts)
    {
        (_hand, _painter) = (new NodeHand(_sheet, texts), new NodePainter(_sheet, texts));
    }

    public IReadOnlyList<NodeAction> Show(IPanelUi ui, string id, NodeGraph graph, NodeView view, IReadOnlyDictionary<string, float>? touched)
    {
        List<NodeAction> actions = [];
        _sheet.Take(graph);
        ui.Canvas(id, 0, canvas =>
        {
            actions = _hand.Update(canvas, view);
            _painter.Draw(canvas, view, touched, _hand.Scene);
        }, DescriptionOf(graph));
        ShowEntry(ui, id, view, actions);
        return actions;
    }

    /// <summary>What an agent is told instead of a picture.</summary>
    public static string DescriptionOf(NodeGraph graph)
    {
        return $"{graph.Boxes.Length} boxes and {graph.Wires.Length} wires. {string.Join(" ", graph.Frames.Select(frame => $"\"{frame.Text}\""))}".TrimEnd();
    }

    /// <summary>The field for the value that is typed, right where the value is.</summary>
    private void ShowEntry(IPanelUi ui, string id, NodeView view, List<NodeAction> actions)
    {
        if (_hand.Entry is not { } entry)
        {
            return;
        }

        if (!_sheet.Shapes.TryGetValue(entry.Box, out var shape) || Array.FindIndex(shape.Inputs, pin => pin.Id == entry.Pin) is not (>= 0 and var index) || !shape.HasValue[index])
        {
            _hand.Entry = null;
            return;
        }

        var pin = shape.Inputs[index];
        var info = pin.Value!;
        var json = pin.Json;
        var name = $"{id}.{entry.Box}.{entry.Pin}";
        entry.Age++;
        if (entry.IsMenu)
        {
            // Whoever shows it for the first time opens it; once it is closed it stays so.
            if (ui.Menu(name, entry.Age == 1, () => [.. (info.Choices ?? []).Select(choice => new PanelMenuItem(choice, choice))]) is { } chosen)
            {
                actions.Add(new NodeTyped(entry.Box, entry.Pin, PanelValues.JsonOf(info, chosen) ?? "\"\""));
                _hand.Entry = null;
            }

            return;
        }

        var (from, to) = shape.PlateOf(index);
        var place = view.ToScreen(_sheet.PlaceOf(entry.Box) + (from + to) / 2);
        var isColor = info.Kind == ValueKind.Color;
        using (ui.On(place, Math.Max((to.X - from.X + 16) * view.Scale, isColor || info.Kind is ValueKind.Text or ValueKind.File ? 150 : 76)))
        {
            var text = pin.Json is null && info.Default is null ? "" : PanelValues.TextOf(json ?? info.Default!);
            if (isColor || info.Choices != null ? ui.Value(name, info, ref json, "") : ui.TextField(name, ref text, "", focus: entry.Age == 1))
            {
                // A sum or a unit is for the field of a number to understand; here a number is a number.
                json = isColor || info.Choices != null ? json : PanelValues.JsonOf(info, text);
                actions.Add(new NodeTyped(entry.Box, entry.Pin, json ?? "\"\"", isColor && ui.IsContinuing));
                if (!isColor)
                {
                    _hand.Entry = null;
                }
            }
            else if (entry.Age > 2 && !ui.HasKeyboard && !isColor && info.Choices == null)
            {
                _hand.Entry = null;
            }
        }

        // The first press somewhere else closes what stays open by itself.
        if (_hand.Entry != null && entry.Age > 2 && actions.Exists(action => action is NodeSelected or NodeAsked or NodeWanted))
        {
            _hand.Entry = null;
        }
    }
}
