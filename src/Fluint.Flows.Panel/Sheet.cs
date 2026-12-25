//
// Sheet.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Flows.Panel;

/// <summary>What is at a place of the drawing. Everything is empty or -1 when it is not that.</summary>
internal readonly record struct Hit(string? Box = null, int Input = -1, int Output = -1, int Row = -1, Strand? Wire = null)
{
    public bool IsPort => Input >= 0 || Output >= 0;
}

/// <summary>Draws the boxes and wires, knows where everything is on the screen, and from where the person looks at it.</summary>
internal sealed class Sheet(Board board, Player player, ILocalizationManager? texts)
{
    private const float TitleText = 12;
    private const float RowText = 11;

    // From the upper edge of a line of text to the middle of its letters.
    private const float RowMiddle = 7;

    // From the upper edge of a row to that of its text.
    private const float TextTop = 0.5f;

    private const float PortSize = 6;
    private const float Rounding = 5;
    private const float LeastScale = 0.05f;
    private const float MostScale = 3;

    // Below this nobody can read the rows, so a box has only its name, in letters that stay as large as they are.
    private const float ReadableScale = 0.65f;
    private const float NameScale = 0.2f;
    private const float SmallestText = 9;

    // How many points a picture has across. More cannot be told apart on a box.
    private const int PicturePoints = 48;
    private const int Shades = 5;

    private readonly Dictionary<string, Face> _faces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpacePicture?> _spaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private object? _facesOf;
    private object? _spacesOf;
    private float _namesFor;
    private Vector2 _size;
    private (string Text, string[] Lines)? _tip;

    /// <summary>What the mouse does. Set by the hand, before it is drawn.</summary>
    public Scene Now
    {
        get;
        set;
    } = new();

    public FlowCamera Camera
    {
        get => board.View.Cameras.TryGetValue(board.Drawing!.Path, out var camera) ? camera : Fit();
        set => board.View.Cameras[board.Drawing!.Path] = value;
    }

    public Vector2 ToPlace(Vector2 onScreen)
    {
        return Camera.Corner + onScreen / Camera.Scale;
    }

    public Vector2 ToScreen(Vector2 place)
    {
        return (place - Camera.Corner) * Camera.Scale;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Where from
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>For the size of the canvas now. The first time, everything can be seen.</summary>
    public void Resize(Vector2 size)
    {
        _size = size;
        if (board.Drawing is { } drawing && !board.View.Cameras.ContainsKey(drawing.Path))
        {
            Camera = Fit();
        }
    }

    public void ShowAll()
    {
        // The next frame knows how large the canvas is.
        board.View.Cameras.Remove(board.Drawing!.Path);
    }

    public void Slide(Vector2 onScreen)
    {
        Camera = Camera with { Corner = Camera.Corner - onScreen / Camera.Scale };
    }

    /// <summary>Makes everything larger, and what is at the mouse stays there.</summary>
    public void Zoom(float by, Vector2 onScreen)
    {
        var (before, scale) = (ToPlace(onScreen), Math.Clamp(Camera.Scale * by, LeastScale, MostScale));
        Camera = new FlowCamera(before - onScreen / scale, scale);
    }

    private FlowCamera Fit()
    {
        const float Margin = 14;
        if (board.Drawing is not { Flow.Boxes.Length: > 0 } drawing || _size.X <= 0)
        {
            return new FlowCamera(-_size / 2, 1);
        }

        var (low, high) = (new Vector2(float.MaxValue, float.MaxValue), new Vector2(float.MinValue, float.MinValue));
        foreach (var box in drawing.Flow.Boxes)
        {
            low = Vector2.Min(low, board.PlaceOf(box.Name));
            high = Vector2.Max(high, board.PlaceOf(box.Name) + board.Shapes[box.Name].Size);
        }

        foreach (var strand in board.Strands.Where(strand => strand.Low != null))
        {
            high = new Vector2(high.X, Math.Max(high.Y, strand.Low!.Value));
        }

        var span = high - low;
        var scale = Math.Clamp(Math.Min((_size.X - 2 * Margin) / span.X, (_size.Y - 2 * Margin) / span.Y), LeastScale, 1);
        return new FlowCamera((low + high) / 2 - _size / 2 / scale, scale);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is where
    // ---------------------------------------------------------------------------------------------------------

    public Hit Find(Vector2 onScreen)
    {
        var place = ToPlace(onScreen);

        // A port is as easy to hit when everything is small.
        var near = Math.Min(8 / Camera.Scale, FlowBoxShape.RowHeight * 0.75f);
        var boxes = board.Drawing!.Flow.Boxes;
        for (var i = boxes.Length - 1; i >= 0; i--)
        {
            var (name, shape) = (boxes[i].Name, board.Shapes[boxes[i].Name]);
            var at = place - board.PlaceOf(name);
            if (at.X < -near || at.Y < 0 || at.X > FlowBoxShape.Width + near || at.Y > shape.Size.Y)
            {
                continue;
            }

            for (var port = 0; port < shape.Inputs.Count; port++)
            {
                if ((at - shape.InputAt(port)).Length() <= near)
                {
                    return new Hit(name, Input: port);
                }
            }

            for (var port = 0; port < shape.Outputs.Count; port++)
            {
                if ((at - shape.OutputAt(port)).Length() <= near)
                {
                    return new Hit(name, Output: port);
                }
            }

            if (at.X < 0 || at.X > FlowBoxShape.Width)
            {
                continue;
            }

            var row = (int)MathF.Floor((at.Y - shape.SettingAt(0)) / FlowBoxShape.RowHeight);
            return new Hit(name, Row: row >= 0 && row < shape.Settings.Count && Camera.Scale >= ReadableScale ? row : -1);
        }

        var reach = 5 / Camera.Scale;
        var (nearest, distance) = (default(Strand), reach);
        foreach (var strand in board.Strands)
        {
            var (min, max) = strand.Bounds;
            if (place.X >= min.X - reach && place.Y >= min.Y - reach && place.X <= max.X + reach && place.Y <= max.Y + reach && strand.DistanceTo(place) is var found && found < distance)
            {
                (nearest, distance) = (strand, found);
            }
        }

        return new Hit(Wire: nearest);
    }

    public IEnumerable<string> In(Vector2 from, Vector2 to)
    {
        var (low, high) = (ToPlace(Vector2.Min(from, to)), ToPlace(Vector2.Max(from, to)));
        return board.Shapes.Where(shape => board.PlaceOf(shape.Key) is var at && at.X < high.X && at.Y < high.Y && at.X + shape.Value.Size.X > low.X && at.Y + shape.Value.Size.Y > low.Y)
            .Select(shape => shape.Key);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(ICanvas canvas)
    {
        var scale = Camera.Scale;
        canvas.Fill(Vector2.Zero, canvas.Size, ThemeColor.Panel);
        if (!ReferenceEquals(_facesOf, board.Shapes))
        {
            _faces.Clear();
            _names.Clear();
            _spaces.Clear();
            _facesOf = board.Shapes;
        }

        if (!ReferenceEquals(_spacesOf, player.Seen))
        {
            _spaces.Clear();
            _spacesOf = player.Seen;
        }

        var (low, high) = (ToPlace(Vector2.Zero), ToPlace(canvas.Size));
        var width = Math.Clamp(1.3f * scale, 1, 2);
        foreach (var strand in board.Strands)
        {
            var (min, max) = strand.Bounds;
            if (min.X > high.X || min.Y > high.Y || max.X < low.X || max.Y < low.Y)
            {
                continue;
            }

            var (isChosen, isHot) = (strand.Ends == board.Wire, ReferenceEquals(strand, Now.Hover.Wire));
            Strand.Draw(canvas, ToScreen(strand.Start), ToScreen(strand.End), strand.Low is { } bottom ? ToScreen(new Vector2(0, bottom)).Y : null, scale,
                isChosen ? ThemeColor.Accent : strand.Kind is FlowKind.Space or FlowKind.Any ? ThemeColor.Faint : ColorOf(strand.Kind), isChosen || isHot ? width + 1.2f : width);
        }

        foreach (var box in board.Drawing!.Flow.Boxes)
        {
            var at = board.PlaceOf(box.Name);
            if (at.X <= high.X && at.Y <= high.Y && at.X + FlowBoxShape.Width + 5 >= low.X && at.Y + board.Shapes[box.Name].Size.Y >= low.Y)
            {
                DrawBox(canvas, box, ToScreen(at), scale);
            }
        }

        if (player.IsLive && scale >= NameScale)
        {
            foreach (var strand in board.Strands)
            {
                DrawNumbers(canvas, strand, scale);
            }
        }

        if (Now.Pulled is { } pulled)
        {
            var (start, end) = pulled.IsFromOutput ? (pulled.From, pulled.To) : (pulled.To, pulled.From);
            Strand.Draw(canvas, start, end, null, scale, pulled.IsWrong ? ThemeColor.Problem : ThemeColor.Accent, 2);
        }

        if (Now.Frame is { } frame)
        {
            canvas.Rectangle(Vector2.Min(frame.From, frame.To), Vector2.Max(frame.From, frame.To), ThemeColor.Accent, true);
        }

        if (Now.Tip is { } tip && Now.Pointer is { } pointer)
        {
            DrawTip(canvas, pointer, tip);
        }
    }

    private void DrawBox(ICanvas canvas, FlowBox box, Vector2 at, float scale)
    {
        var shape = board.Shapes[box.Name];
        var end = at + shape.Size * scale;
        var isSelected = board.View.Selected.Contains(box.Name);
        var problem = board.Wrong.GetValueOrDefault(box.Name);
        var color = isSelected ? ThemeColor.Accent : problem is { IsError: true } ? ThemeColor.Problem : problem != null ? ThemeColor.Warning
            : Now.Hover.Box == box.Name ? ThemeColor.Muted : ThemeColor.Pressed;
        var (edge, rounding) = (new Vector2(isSelected || problem != null ? 1.6f : 1), Rounding * scale);
        canvas.Fill(at - edge, end + edge, color, 1, rounding + edge.X);
        canvas.Fill(at, end, ThemeColor.Field, 1, rounding);

        // Ports are where wires begin, so they are there however small the box is.
        var half = Math.Max(PortSize * scale, 3) / 2;
        for (var i = 0; i < shape.Inputs.Count; i++)
        {
            DrawPort(canvas, at + shape.InputAt(i) * scale, half, shape.Inputs[i].Kind, Now.Hover == new Hit(box.Name, Input: i));
        }

        for (var i = 0; i < shape.Outputs.Count; i++)
        {
            DrawPort(canvas, at + shape.OutputAt(i) * scale, half, shape.Outputs[i].Kind, Now.Hover == new Hit(box.Name, Output: i));
        }

        if (scale < ReadableScale)
        {
            if (scale >= NameScale)
            {
                DrawName(canvas, box.Name, at, scale, problem is { IsError: true } ? ThemeColor.Problem : ThemeColor.Text);
                if (shape.HasPicture && player.IsLive)
                {
                    // There are no rows now, so the picture has their place.
                    var top = Math.Max(FlowBoxShape.TitleHeight * scale, SmallestText + 4);
                    DrawPicture(canvas, at + new Vector2(5, top), shape.Size * scale - new Vector2(10, top + 4), shape);
                }
            }

            return;
        }

        if (!_faces.TryGetValue(box.Name, out var face))
        {
            _faces.Add(box.Name, face = FaceOf(canvas, shape));
        }

        canvas.Text(at + new Vector2(8, 3) * scale, face.Title, problem is { IsError: true } ? ThemeColor.Problem : ThemeColor.Text, TitleText * scale);
        if (face.Node.Length > 0)
        {
            canvas.Text(at + new Vector2(FlowBoxShape.Width - 8 - face.NodeWidth, 3.5f) * scale, face.Node, ThemeColor.Muted, RowText * scale);
        }

        if (shape.HasPicture)
        {
            DrawPicture(canvas, at + new Vector2(12, FlowBoxShape.TitleHeight + 1) * scale, new Vector2(FlowBoxShape.Width - 24, shape.PortsHeight - 5) * scale, shape);
        }

        for (var i = 0; i < face.Inputs.Length; i++)
        {
            canvas.Text(at + new Vector2(9, shape.InputAt(i).Y - RowMiddle) * scale, face.Inputs[i], ThemeColor.Muted, RowText * scale);
        }

        for (var i = 0; i < face.Outputs.Length; i++)
        {
            var (text, wide) = face.Outputs[i];
            canvas.Text(at + new Vector2(FlowBoxShape.Width - 9 - wide, shape.OutputAt(i).Y - RowMiddle) * scale, text, ThemeColor.Muted, RowText * scale);
        }

        for (var i = 0; i < shape.Settings.Count; i++)
        {
            DrawRow(canvas, at, scale, box, shape, face, i);
        }

        if (shape.Hidden > 0)
        {
            canvas.Text(at + new Vector2(9, shape.SettingAt(shape.Settings.Count) + TextTop) * scale, face.More, ThemeColor.Muted, RowText * scale);
        }
    }

    private void DrawName(ICanvas canvas, string name, Vector2 at, float scale, ThemeColor color)
    {
        if (_namesFor != scale)
        {
            _names.Clear();
            _namesFor = scale;
        }

        if (!_names.TryGetValue(name, out var text))
        {
            _names.Add(name, text = Fitted(canvas, name, FlowBoxShape.Width * scale - 5, SmallestText).Text);
        }

        canvas.Text(at + new Vector2(3, Math.Max((FlowBoxShape.TitleHeight * scale - SmallestText) / 2 - 1, 0)), text, color, SmallestText);
    }

    private void DrawRow(ICanvas canvas, Vector2 at, float scale, FlowBox box, FlowBoxShape shape, Face face, int index)
    {
        var (setting, top) = (shape.Settings[index], shape.SettingAt(index));
        if (index == 0)
        {
            var line = at + new Vector2(0, top) * scale;
            canvas.Line(line, line + new Vector2(FlowBoxShape.Width * scale, 0), ThemeColor.Hover, 1);
        }

        if (Now.Hover == new Hit(box.Name, Row: index))
        {
            canvas.Fill(at + new Vector2(1, top) * scale, at + new Vector2(FlowBoxShape.Width - 1, top + FlowBoxShape.RowHeight) * scale, ThemeColor.Accent, 0.1f);
        }

        // While it is dragged, the hand is ahead of the file.
        var row = face.Rows[index];
        var value = board.ValueOf(box.Name, setting.Name);
        var (text, wide) = value == row.Json ? (row.Value, row.Width) : Fitted(canvas, TextOf(setting, value), 70);
        canvas.Text(at + new Vector2(9, top + TextTop) * scale, row.Name, ThemeColor.Muted, RowText * scale);
        canvas.Text(at + new Vector2(FlowBoxShape.Width - 9 - wide, top + TextTop) * scale, text, value == null ? ThemeColor.Muted : value.StartsWith("\"$", StringComparison.Ordinal) ? ThemeColor.Information : ThemeColor.AccentHover, RowText * scale);
    }

    private static void DrawPort(ICanvas canvas, Vector2 at, float half, FlowKind kind, bool isHot)
    {
        half += isHot ? 1.5f : 0;
        var corner = new Vector2(half, half);
        canvas.Fill(at - corner - Vector2.One, at + corner + Vector2.One, ThemeColor.Panel, 1, half + 1);
        canvas.Fill(at - corner, at + corner, ColorOf(kind), 1, half);
    }

    private void DrawNumbers(ICanvas canvas, Strand strand, float scale)
    {
        if (player.StatusOf(strand) is not { } status)
        {
            return;
        }

        // Where there is little room, how many went through counts more than what they were.
        var isWide = scale >= ReadableScale;
        var size = isWide ? 10 * scale : SmallestText;
        var text = isWide && status.Value is { } value ? $"{Texts.Short(status.Total)} · {Texts.Short(value)}" : Texts.Short(status.Total);
        var half = new Vector2(canvas.WidthOf(text, size) / 2 + 2, size * 0.65f);
        // Between two boxes that are close, it would hide their names.
        if (!isWide && (strand.End - strand.Start).Length() * scale < half.X * 2 + 4)
        {
            return;
        }

        var at = ToScreen(strand.Middle);
        if (at.X + half.X < 0 || at.Y + half.Y < 0 || at.X - half.X > canvas.Size.X || at.Y - half.Y > canvas.Size.Y)
        {
            return;
        }

        canvas.Fill(at - half, at + half, ThemeColor.Panel, 0.85f, 3);
        canvas.Text(at - half + new Vector2(2, 0), text, status.Last > 0 ? ThemeColor.Text : ThemeColor.Muted, size);
    }

    /// <summary>What the box does: the layer of the grid it works with, or the spaces it has sent.</summary>
    private void DrawPicture(ICanvas canvas, Vector2 at, Vector2 size, FlowBoxShape shape)
    {
        if (shape.Layer is { } layer)
        {
            DrawLayer(canvas, at, size, layer);
            return;
        }

        if (!_spaces.TryGetValue(shape.Box.Name, out var picture))
        {
            _spaces.Add(shape.Box.Name, picture = player.SpacesOf(shape.Box.Name) is { Count: > 0 } spaces ? new SpacePicture(spaces) : null);
        }

        picture?.Draw(canvas, at, size);
    }

    private void DrawLayer(ICanvas canvas, Vector2 at, Vector2 size, string layer)
    {
        if (player.PictureOf(layer, PicturePoints) is not { } picture)
        {
            return;
        }

        var point = Math.Min(size.X / picture.Width, size.Y / picture.Height);
        var corner = at + (size - new Vector2(picture.Width, picture.Height) * point) / 2;
        var most = picture.Values.Max();
        if (most <= 0)
        {
            return;
        }

        // Neighbours that look the same are one rectangle.
        for (var y = 0; y < picture.Height; y++)
        {
            for (var x = 0; x < picture.Width;)
            {
                var (from, shade) = (x, ShadeAt(x, y));
                while (x < picture.Width && ShadeAt(x, y) == shade)
                {
                    x++;
                }

                if (shade > 0)
                {
                    canvas.Fill(corner + new Vector2(from, y) * point, corner + new Vector2(x, y + 1) * point, ThemeColor.Pending, shade / (float)Shades);
                }
            }
        }

        int ShadeAt(int x, int y)
        {
            return picture.Values[y * picture.Width + x] is > 0 and var value ? Math.Clamp((int)Math.Ceiling(value / most * Shades), 1, Shades) : 0;
        }
    }

    private void DrawTip(ICanvas canvas, Vector2 pointer, (string Text, bool IsProblem) tip)
    {
        const float Widest = 280;
        const float Size = 12;
        const float Line = 16;
        if (_tip?.Text != tip.Text)
        {
            _tip = (tip.Text, Wrap(canvas, tip.Text, Widest, Size));
        }

        var lines = _tip!.Value.Lines;
        var size = new Vector2(lines.Max(line => canvas.WidthOf(line, Size)) + 14, lines.Length * Line + 8);
        var at = pointer + new Vector2(14, 18);
        at = new Vector2(Math.Max(Math.Min(at.X, canvas.Size.X - size.X - 2), 2), at.Y + size.Y > canvas.Size.Y ? Math.Max(pointer.Y - size.Y - 8, 2) : at.Y);
        canvas.Fill(at - Vector2.One, at + size + Vector2.One, tip.IsProblem ? ThemeColor.Problem : ThemeColor.Pressed, 1, Rounding + 1);
        canvas.Fill(at, at + size, ThemeColor.Raised, 1, Rounding);
        for (var i = 0; i < lines.Length; i++)
        {
            canvas.Text(at + new Vector2(7, 4 + i * Line), lines[i], tip.IsProblem ? ThemeColor.Problem : i == 0 ? ThemeColor.Text : ThemeColor.Muted, Size);
        }
    }

    private static string[] Wrap(ICanvas canvas, string text, float widest, float size)
    {
        var lines = new List<string>();
        foreach (var part in text.Split('\n'))
        {
            var line = "";
            foreach (var word in part.Split(' '))
            {
                var longer = line.Length == 0 ? word : $"{line} {word}";
                if (line.Length > 0 && canvas.WidthOf(longer, size) > widest)
                {
                    lines.Add(line);
                    longer = word;
                }

                line = longer;
            }

            lines.Add(line);
        }

        return [.. lines];
    }

    public static ThemeColor ColorOf(FlowKind kind)
    {
        return kind switch
        {
            FlowKind.Number => ThemeColor.Information,
            FlowKind.Place => ThemeColor.Success,
            FlowKind.Block => ThemeColor.Other,
            FlowKind.Cell => ThemeColor.Pending,
            _ => ThemeColor.Muted
        };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Texts that fit
    // ---------------------------------------------------------------------------------------------------------

    private Face FaceOf(ICanvas canvas, FlowBoxShape shape)
    {
        var box = shape.Box;
        var called = box.IsFlow ? FlowFiles.NameOf(box.Node) : box.Node;
        var (title, wide) = Fitted(canvas, box.Name, FlowBoxShape.Width - 16, TitleText);
        // What it is, unless its name says that already or there is no room for it.
        var (node, nodeWidth) = box.Name.StartsWith(called, StringComparison.Ordinal) || FlowBoxShape.Width - 24 - wide < 24 ? ("", 0) : Fitted(canvas, called, FlowBoxShape.Width - 24 - wide);
        var both = shape.PortRows == 0 ? 0 : (FlowBoxShape.Width - 28) / 2;
        return new Face(title, node, nodeWidth,
            [.. shape.Inputs.Select((port, i) => Fitted(canvas, NameOf(port, shape.Inputs), i < shape.Outputs.Count ? both : 2 * both).Text)],
            [.. shape.Outputs.Select((port, i) => Fitted(canvas, NameOf(port, shape.Outputs), i < shape.Inputs.Count ? both : 2 * both))],
            [.. shape.Settings.Select(Row)], texts.Text("more", "{0} more", shape.Hidden));

        // Beside a picture there is room for a name only where one has to choose. Whoever points at a port is told its name.
        string NameOf(FlowPort port, IReadOnlyList<FlowPort> ports)
        {
            return shape.HasPicture && ports.Count == 1 ? "" : port.Name;
        }

        (string? Json, string Name, string Value, float Width) Row(ValueInfo setting)
        {
            var json = box.Settings[setting.Name];
            var (value, valueWidth) = Fitted(canvas, TextOf(setting, json), 70);
            return (json, Fitted(canvas, setting.Title, FlowBoxShape.Width - 26 - valueWidth).Text, value, valueWidth);
        }
    }

    private string TextOf(ValueInfo setting, string? json)
    {
        json ??= setting.Default;
        return json switch
        {
            null or "null" or "\"\"" => "-",
            "true" => texts.Text("yes", "yes"),
            "false" => texts.Text("no", "no"),
            _ => setting.Unit is { Length: > 0 } unit && !json.StartsWith('"') ? $"{json} {unit}" : PanelValues.TextOf(json)
        };
    }

    private static (string Text, float Width) Fitted(ICanvas canvas, string text, float room, float size = RowText)
    {
        var wide = canvas.WidthOf(text, size);
        if (wide <= room)
        {
            return (text, wide);
        }

        var (fits, tooLong) = (0, text.Length);
        while (tooLong - fits > 1)
        {
            var half = (fits + tooLong) / 2;
            (fits, tooLong) = canvas.WidthOf(text[..half] + "..", size) <= room ? (half, tooLong) : (fits, half);
        }

        text = text[..fits] + "..";
        return (text, canvas.WidthOf(text, size));
    }

    private sealed record Face(string Title, string Node, float NodeWidth, string[] Inputs, (string Text, float Width)[] Outputs, (string? Json, string Name, string Value, float Width)[] Rows, string More);
}

/// <summary>What the mouse does with the drawing, in points of the canvas.</summary>
internal sealed record Scene
{
    public Vector2? Pointer
    {
        get;
        init;
    }

    public Hit Hover
    {
        get;
        init;
    }

    /// <summary>The rectangle that selects boxes.</summary>
    public (Vector2 From, Vector2 To)? Frame
    {
        get;
        init;
    }

    /// <summary>A wire that is not let go yet.</summary>
    public (Vector2 From, Vector2 To, bool IsFromOutput, bool IsWrong)? Pulled
    {
        get;
        init;
    }

    public (string Text, bool IsProblem)? Tip
    {
        get;
        init;
    }
}
