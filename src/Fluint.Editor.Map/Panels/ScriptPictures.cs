//
// ScriptPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>Small drawings of the scripts in a project: their boxes where they are, without those in functions, and the wires between them. For the main thread.</summary>
internal sealed class ScriptPictures(IScriptFormat format, IVirtualFileSystem project)
{
    // Drawn by hand or by an agent, a script has some thousand letters. A larger one would stop the frame it is read in.
    private const long LargestFile = 1_000_000;

    private const int Most = 500;

    private readonly Dictionary<string, (DateTime? Changed, ScriptSketch? Drawing)> _known = new(StringComparer.Ordinal);
    private bool _hasRead;

    /// <summary>Once per frame, before the first <see cref="Of" />.</summary>
    public void Begin()
    {
        _hasRead = false;
        if (_known.Count > Most)
        {
            _known.Clear();
        }
    }

    /// <summary>The drawing of a script, or null when there is none yet or the file cannot be read. One file is read per frame.</summary>
    public ScriptSketch? Of(FileEntry file)
    {
        if (file.Size > LargestFile || !ScriptFiles.IsScript(file.Path))
        {
            return null;
        }

        var isKnown = _known.TryGetValue(file.Path, out var entry);
        if ((!isKnown || entry.Changed != file.Changed) && !_hasRead)
        {
            _hasRead = true;
            _known[file.Path] = entry = (file.Changed, Read(file.Path));
        }

        return entry.Drawing;
    }

    private ScriptSketch? Read(string path)
    {
        try
        {
            // One that was written by hand can have no places yet. Then all boxes are on top of each other.
            var boxes = format.Read(path, project.Read(path)).Boxes.Where(box => box.In.Length == 0).ToList();
            return boxes.Count == 0 || (boxes.Count > 1 && boxes.TrueForAll(box => box.Position == boxes[0].Position)) ? null : new ScriptSketch(boxes);
        }
        catch (Exception exception) when (exception is LevelEditException or IOException or UnauthorizedAccessException)
        {
            // Then it has only an icon. When the file changes it is tried again.
            return null;
        }
    }
}

/// <summary>The boxes and wires of a script without anything that can be read.</summary>
internal sealed class ScriptSketch
{
    // In the units of the drawing. A real box is flatter than this, but then it would be a line on a tile.
    private static readonly Vector2 Box = new(110, 70);

    // One box alone would fill the tile.
    private const float MostScale = 0.13f;

    private readonly List<Vector2> _boxes;
    private readonly List<(Vector2 From, Vector2 To)> _wires;
    private readonly Vector2 _low;
    private readonly Vector2 _high;

    public ScriptSketch(IReadOnlyList<ScriptBox> boxes)
    {
        var places = boxes.ToDictionary(box => box.Name, box => box.Position);
        _boxes = [.. places.Values];
        _wires = [.. boxes.SelectMany(box => box.Then.Select(step => (From: box.Name, To: step.Box)).Concat(box.From.Select(wire => (From: wire.Box, To: box.Name))))
            .Where(wire => places.ContainsKey(wire.From) && places.ContainsKey(wire.To))
            .Select(wire => (places[wire.From] + new Vector2(Box.X, Box.Y / 2), places[wire.To] + new Vector2(0, Box.Y / 2))).Distinct()];
        _low = _boxes.Aggregate(Vector2.Min);
        _high = _boxes.Aggregate(Vector2.Max) + Box;
    }

    /// <summary>Draws it into the middle of a part of a canvas.</summary>
    public void Draw(ICanvas canvas, Vector2 from, Vector2 to)
    {
        var (room, span) = (to - from, _high - _low);
        var scale = Math.Min(Math.Min(room.X / span.X, room.Y / span.Y), MostScale);
        var offset = from + (room - span * scale) / 2 - _low * scale;
        foreach (var (start, end) in _wires)
        {
            var (a, b) = (start * scale + offset, end * scale + offset);
            var bend = new Vector2(Math.Clamp(Math.Abs(b.X - a.X) / 2, 2, 12), 0);
            canvas.Curve(a, a + bend, b - bend, b, ThemeColor.Muted, 1);
        }

        // With many boxes on one tile they would not be seen any more.
        var size = Vector2.Max(Box * scale, new Vector2(4, 3));
        foreach (var box in _boxes)
        {
            var at = box * scale + offset;
            canvas.Fill(at, at + size, ThemeColor.Accent, 1, 1);
        }
    }
}
