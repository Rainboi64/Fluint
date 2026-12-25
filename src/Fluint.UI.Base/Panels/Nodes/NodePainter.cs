//
// NodePainter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels.Nodes;

/// <summary>Draws the boxes and the wires. Only what can be seen, and in a small drawing without what could not be read.</summary>
internal sealed class NodePainter(NodeSheet sheet, ILocalizationManager texts)
{
    private const float Rounding = 4;
    private const float Spacing = 20;
    private const float OrderWidth = 2.4f;
    private const float ValueWidth = 1.5f;
    private const float WidestTip = 280;
    private const float WidestProblem = 210;

    // Below these sizes a text is only a smear.
    private const float ReadableScale = 0.5f;
    private const float TitleScale = 0.32f;

    // How a text is cut or wrapped, by what decides that. Measuring takes longer than drawing.
    private readonly Dictionary<(string Text, float Widest, bool Wraps), string[]> _fitted = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    public void Draw(ICanvas canvas, NodeView view, NodeLive? live, NodeScene scene)
    {
        if (_fitted.Count > 4000)
        {
            _fitted.Clear();
        }

        canvas.Fill(Vector2.Zero, canvas.Size, ThemeColor.Pane);
        DrawDots(canvas, view);
        foreach (var frame in sheet.Graph.Frames)
        {
            DrawFrame(canvas, view, frame);
        }

        _seen.Clear();
        var (low, high) = (view.ToDrawing(Vector2.Zero), view.ToDrawing(canvas.Size));
        foreach (var (id, shape) in sheet.Shapes)
        {
            var at = sheet.PlaceOf(id);
            if (at.X < high.X + 12 && at.Y < high.Y + 60 && at.X + shape.Size.X > low.X - 12 && at.Y + shape.Size.Y > low.Y - 60)
            {
                _seen.Add(id);
            }
        }

        DrawWires(canvas, view, live, scene);
        foreach (var box in sheet.Graph.Boxes)
        {
            if (_seen.Contains(box.Id) && !view.Selected.Contains(box.Id))
            {
                DrawBox(canvas, view, live, box, scene);
            }
        }

        // What is selected lies on top, so that it stays in sight while it is moved.
        foreach (var id in view.Selected.Where(_seen.Contains))
        {
            DrawBox(canvas, view, live, sheet.Box(id)!, scene);
        }

        if (live != null && view.Scale >= ReadableScale)
        {
            foreach (var (end, text) in live.Values)
            {
                DrawValue(canvas, view, end, text);
            }
        }

        if (scene.Pulled is var (from, isOutput, color, isOrder, isWrong))
        {
            var (start, end) = isOutput ? (from, scene.Pointer) : (scene.Pointer, from);
            var (towards, coming) = NodeSheet.BendOf(start, end, view.Scale);
            canvas.Curve(start, towards, coming, end, isWrong ? ThemeColor.Problem : CanvasColor.FromData(color), (isOrder ? OrderWidth : 2) * Math.Clamp(view.Scale, 0.6f, 1.5f));
        }

        if (scene.Frame is var (a, b))
        {
            canvas.Rectangle(Vector2.Min(a, b), Vector2.Max(a, b), ThemeColor.Accent);
        }

        if (scene.Tip is { } tip)
        {
            DrawTip(canvas, scene.Pointer, tip);
        }
    }

    private static void DrawDots(ICanvas canvas, NodeView view)
    {
        var step = Spacing;
        while (step * view.Scale < 14)
        {
            step *= 4;
        }

        var from = view.ToDrawing(Vector2.Zero);
        var first = view.ToScreen(new Vector2(MathF.Floor(from.X / step) * step, MathF.Floor(from.Y / step) * step));
        var half = Math.Clamp(view.Scale, 0.8f, 1.4f) * 0.75f;
        for (var x = first.X; x < canvas.Size.X; x += step * view.Scale)
        {
            for (var y = first.Y; y < canvas.Size.Y; y += step * view.Scale)
            {
                canvas.Fill(new Vector2(x - half, y - half), new Vector2(x + half, y + half), ThemeColor.Border);
            }
        }
    }

    private void DrawFrame(ICanvas canvas, NodeView view, NodeFrame frame)
    {
        var (from, scale) = (view.ToScreen(sheet.PlaceOf(frame.Id)), view.Scale);
        var to = from + sheet.SizeOf(frame.Id) * scale;
        if (to.X < 0 || to.Y < 0 || from.X > canvas.Size.X || from.Y > canvas.Size.Y)
        {
            return;
        }

        var isSelected = view.Selected.Contains(frame.Id);
        canvas.Fill(from - Vector2.One, to + Vector2.One, isSelected ? ThemeColor.Accent : ThemeColor.Border, 1, Rounding * scale + 1);
        canvas.Fill(from, to, ThemeColor.Pane, 1, Rounding * scale);
        canvas.Fill(from, to, ThemeColor.Raised, 0.45f, Rounding * scale);
        canvas.Triangle(to - new Vector2(10, 3) * scale, to - new Vector2(3, 10) * scale, to - new Vector2(3, 3) * scale, ThemeColor.Pressed);
        // The text of a comment can be read from further away, because that is what one looks for there.
        var size = Math.Max(NodeShape.TextSize * scale, Math.Min(11, 13 * scale * 2));
        var lines = Wrap(canvas, frame.Text, Math.Max((to.X - from.X - 16) * NodeShape.TextSize / size, 20));
        for (var i = 0; i < lines.Length && from.Y + (i + 1) * size * 1.35f + 4 < to.Y; i++)
        {
            canvas.Text(from + new Vector2(8, 5 + i * size * 1.35f), lines[i], ThemeColor.Muted, size);
        }
    }

    private void DrawWires(ICanvas canvas, NodeView view, NodeLive? live, NodeScene scene)
    {
        var width = Math.Clamp(view.Scale, 0.45f, 1.6f);
        var isLive = live is { Used.Count: > 0 };
        foreach (var strand in sheet.Strands)
        {
            if (strand.Ends == scene.Taken)
            {
                continue;
            }

            var (from, to) = (view.ToScreen(sheet.PlaceOf(strand.Ends.From.Box) + strand.From), view.ToScreen(sheet.PlaceOf(strand.Ends.To.Box) + strand.To));
            var (towards, coming) = NodeSheet.BendOf(from, to, view.Scale);
            if (Math.Max(Math.Max(from.X, to.X), towards.X) < 0 || Math.Min(Math.Min(from.X, to.X), coming.X) > canvas.Size.X || Math.Max(from.Y, to.Y) < 0 || Math.Min(from.Y, to.Y) > canvas.Size.Y)
            {
                continue;
            }

            var isUsed = live?.Used.Contains(strand.Ends) == true;
            var isMarked = view.Wire == strand.Ends || scene.Hover.Wire == strand.Ends;
            var opacity = isLive && !isUsed && strand.IsOrder ? 0.3f : strand.IsOrder || isUsed ? 1 : 0.85f;
            if (isMarked)
            {
                canvas.Curve(from, towards, coming, to, (CanvasColor)ThemeColor.Accent with { Opacity = view.Wire == strand.Ends ? 0.9f : 0.45f }, (strand.IsOrder ? OrderWidth : ValueWidth) * width + 3);
            }

            canvas.Curve(from, towards, coming, to, CanvasColor.FromData(strand.Color) with { Opacity = opacity }, (strand.IsOrder ? OrderWidth : ValueWidth) * width);
        }
    }

    private void DrawBox(ICanvas canvas, NodeView view, NodeLive? live, NodeBox box, NodeScene scene)
    {
        var (shape, scale) = (sheet.Shapes[box.Id], view.Scale);
        var from = view.ToScreen(sheet.PlaceOf(box.Id));
        var to = from + shape.Size * scale;
        var isPill = box.Look == NodeLook.Pill;
        var round = (isPill ? NodeShape.PillHeight / 2 : Rounding) * scale;
        if (live?.Touched.GetValueOrDefault(box.Id) is > 0 and var fresh)
        {
            canvas.Fill(from - new Vector2(4, 4), to + new Vector2(4, 4), ThemeColor.Other, fresh * 0.6f, round + 4);
        }

        var isSelected = view.Selected.Contains(box.Id);
        var edge = isSelected || box.Problem != null ? 1.5f : 1;
        canvas.Fill(from - new Vector2(edge, edge), to + new Vector2(edge, edge), isSelected ? ThemeColor.Accent : box.Problem is { } wrong ? wrong.IsError ? ThemeColor.Problem : ThemeColor.Pending : ThemeColor.Pressed, 1, round + edge);
        canvas.Fill(from, to, ThemeColor.Field, 1, round);
        var isReadable = scale >= ReadableScale;
        if (isPill)
        {
            if (isReadable)
            {
                Write(canvas, box.Title, from.X + 13 * scale, (from.Y + to.Y) / 2, shape.Size.X - 20, scale, ThemeColor.Text);
            }
        }
        else
        {
            DrawTitle(canvas, box, from, to, scale, round);
        }

        for (var i = 0; i < shape.Inputs.Length; i++)
        {
            var pin = shape.Inputs[i];
            var end = new NodeEnd(box.Id, pin.Id, false);
            var at = from + shape.InputAt(i) * scale;
            if (isReadable && !isPill)
            {
                Write(canvas, pin.Label, from.X + NodeShape.Margin * scale, at.Y, shape.Size.X, scale, ThemeColor.Muted);
                if (shape.HasValue[i])
                {
                    DrawPlate(canvas, from, scale, shape, i, scene.Hover is { IsValue: true } hover && hover.Box == box.Id && hover.Input == i);
                }
            }

            DrawPin(canvas, at, pin, scale, IsWired(end), scene.Hover is { IsPin: true, Output: < 0 } over && over.Box == box.Id && over.Input == i);
        }

        for (var i = 0; i < shape.Outputs.Length; i++)
        {
            var pin = shape.Outputs[i];
            var at = from + shape.OutputAt(i) * scale;
            if (isReadable && !isPill && pin.Label.Length > 0)
            {
                Write(canvas, pin.Label, to.X - NodeShape.Margin * scale, at.Y, shape.Size.X, scale, ThemeColor.Muted, true);
            }

            DrawPin(canvas, at, pin, scale, IsWired(new NodeEnd(box.Id, pin.Id, true)), scene.Hover.Box == box.Id && scene.Hover.Output == i);
        }

        if (box.Problem is { } problem && isReadable)
        {
            var size = 11 * Math.Min(scale, 1.2f);
            var lines = Wrap(canvas, problem.Text, Math.Max(WidestProblem, shape.Size.X) * NodeShape.TextSize / 11);
            for (var i = 0; i < lines.Length; i++)
            {
                canvas.Text(new Vector2(from.X + 2, to.Y + 5 + i * size * 1.3f), lines[i], problem.IsError ? ThemeColor.Problem : ThemeColor.Pending, size);
            }
        }
    }

    private void DrawTitle(ICanvas canvas, NodeBox box, Vector2 from, Vector2 to, float scale, float round)
    {
        var bottom = Math.Min(from.Y + NodeShape.TitleHeight * scale, to.Y);
        var color = box.Look switch
        {
            NodeLook.Start => ThemeColor.AccentFill,
            _ => ThemeColor.Hover
        };
        // Round at the top only: a round one, and below its curve a straight one.
        canvas.Fill(from, new Vector2(to.X, bottom), color, 1, round);
        canvas.Fill(new Vector2(from.X, Math.Min(from.Y + round, bottom)), new Vector2(to.X, bottom), color);
        if (box.Look == NodeLook.Quiet)
        {
            canvas.Fill(from, new Vector2(to.X, bottom), ThemeColor.Pending, 0.13f, round);
        }

        if (scale >= TitleScale)
        {
            Write(canvas, box.Title, from.X + NodeShape.Margin * scale, (from.Y + bottom) / 2, sheet.Shapes[box.Id].Size.X - 2 * NodeShape.Margin, scale, ThemeColor.Text);
        }
    }

    private void DrawPlate(ICanvas canvas, Vector2 box, float scale, NodeShape shape, int input, bool isHot)
    {
        var (from, to) = shape.PlateOf(input);
        canvas.Fill(box + from * scale - Vector2.One, box + to * scale + Vector2.One, isHot ? ThemeColor.Accent : ThemeColor.Border, 1, 3 * scale + 1);
        canvas.Fill(box + from * scale, box + to * scale, ThemeColor.Backdrop, 1, 3 * scale);
        var pin = shape.Inputs[input];
        if (pin.Value?.Kind == Layer.Values.ValueKind.Color && uint.TryParse(NodeShape.TextOf(pin).TrimStart('#'), System.Globalization.NumberStyles.HexNumber, null, out var color))
        {
            canvas.Fill(box + (from + new Vector2(3, 3)) * scale, box + (to - new Vector2(3, 3)) * scale, CanvasColor.FromData(color), 1, 2 * scale);
            return;
        }

        var text = NodeShape.TextOf(pin) switch
        {
            "true" => texts.Fetch("nodes.on", "on"),
            "false" => texts.Fetch("nodes.off", "off"),
            var other => other
        };
        Write(canvas, text, box.X + (from.X + NodeShape.PlateMargin) * scale, box.Y + (from.Y + to.Y) / 2 * scale, to.X - from.X - 2 * NodeShape.PlateMargin, scale, ThemeColor.Text);
    }

    private static void DrawPin(ICanvas canvas, Vector2 at, NodePin pin, float scale, bool isWired, bool isHot)
    {
        var color = isHot ? (CanvasColor)ThemeColor.Accent : CanvasColor.FromData(pin.Color);
        var size = scale * (isHot ? 1.3f : 1);
        if (pin.IsOrder)
        {
            // An arrow. It is hollow while nothing is there.
            Arrow(size, color);
            if (!isWired)
            {
                Arrow(size * 0.6f, ThemeColor.Field);
            }

            return;
        }

        Circle(4.5f * size, color);
        if (!isWired)
        {
            Circle(2.8f * size, ThemeColor.Backdrop);
        }

        return;

        void Circle(float radius, CanvasColor fill)
        {
            canvas.Fill(at - new Vector2(radius, radius), at + new Vector2(radius, radius), fill, 1, radius);
        }

        void Arrow(float by, CanvasColor fill)
        {
            canvas.Triangle(at + new Vector2(-4.5f, -5.5f) * by, at + new Vector2(6, 0) * by, at + new Vector2(-4.5f, 5.5f) * by, fill);
        }
    }

    private void DrawValue(ICanvas canvas, NodeView view, NodeEnd end, string text)
    {
        if (!_seen.Contains(end.Box) || sheet.Shapes[end.Box].PlaceOf(end) is not { } pin)
        {
            return;
        }

        var size = 11 * Math.Min(view.Scale, 1.2f);
        var at = view.ToScreen(sheet.PlaceOf(end.Box) + pin) + new Vector2(8, -17) * view.Scale;
        var wide = canvas.WidthOf(text, size);
        canvas.Fill(at - new Vector2(4, 1), at + new Vector2(wide + 4, size * 1.3f + 1), ThemeColor.Backdrop, 0.92f, 3);
        canvas.Text(at, text, CanvasColor.FromData(sheet.PinOf(end)!.Color), size);
    }

    private bool IsWired(NodeEnd end)
    {
        return end.IsOutput ? sheet.WiredOutputs.Contains(end) : sheet.WiredInputs.Contains(end);
    }

    /// <summary>One line of text around a height, cut when it is wider than it may be.</summary>
    private void Write(ICanvas canvas, string text, float left, float middle, float widest, float scale, ThemeColor color, bool isRight = false)
    {
        if (text.Length == 0)
        {
            return;
        }

        var size = NodeShape.TextSize * scale;
        if (!_fitted.TryGetValue((text, widest, false), out var known))
        {
            var fitted = text;
            while (fitted.Length > 1 && canvas.WidthOf(fitted, NodeShape.TextSize) > widest)
            {
                fitted = fitted[..^(fitted.EndsWith('…') ? 2 : 1)].TrimEnd() + "…";
            }

            _fitted.Add((text, widest, false), known = [fitted]);
        }

        canvas.Text(new Vector2(isRight ? left - canvas.WidthOf(known[0], size) : left, middle - size * 0.62f), known[0], color, size);
    }

    private string[] Wrap(ICanvas canvas, string text, float widest)
    {
        if (_fitted.TryGetValue((text, widest, true), out var known))
        {
            return known;
        }

        var lines = new List<string>();
        foreach (var part in text.Split('\n'))
        {
            var line = "";
            foreach (var word in part.Split(' '))
            {
                var longer = line.Length == 0 ? word : $"{line} {word}";
                if (line.Length > 0 && canvas.WidthOf(longer, NodeShape.TextSize) > widest)
                {
                    lines.Add(line);
                    longer = word;
                }

                line = longer;
            }

            lines.Add(line);
        }

        _fitted.Add((text, widest, true), known = [.. lines]);
        return known;
    }

    private void DrawTip(ICanvas canvas, Vector2 pointer, (string Text, bool IsProblem) tip)
    {
        const float Line = 16;
        var lines = Wrap(canvas, tip.Text, WidestTip);
        var size = new Vector2(lines.Max(line => canvas.WidthOf(line, NodeShape.TextSize)) + 14, lines.Length * Line + 8);
        var at = pointer + new Vector2(14, 18);
        at = new Vector2(Math.Max(Math.Min(at.X, canvas.Size.X - size.X - 2), 2), at.Y + size.Y > canvas.Size.Y ? Math.Max(pointer.Y - size.Y - 8, 2) : at.Y);
        canvas.Fill(at - Vector2.One, at + size + Vector2.One, tip.IsProblem ? ThemeColor.Problem : ThemeColor.Pressed, 1, Rounding + 1);
        canvas.Fill(at, at + size, ThemeColor.Raised, 1, Rounding);
        for (var i = 0; i < lines.Length; i++)
        {
            canvas.Text(at + new Vector2(7, 4 + i * Line), lines[i], tip.IsProblem ? ThemeColor.Problem : i == 0 ? ThemeColor.Text : ThemeColor.Muted, NodeShape.TextSize);
        }
    }
}
