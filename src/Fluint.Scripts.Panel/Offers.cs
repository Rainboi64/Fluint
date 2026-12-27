//
// Offers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>Something that can be done in the drawing right now.</summary>
/// <param name="Id">Never translated.</param>
/// <param name="Title">What it is called.</param>
/// <param name="Run">Does it.</param>
/// <param name="Problem">Why it cannot be done, or null.</param>
/// <param name="Keys">The keys that do the same.</param>
/// <param name="StartsGroup">Whether it is about something else than those before it.</param>
internal sealed record Offer(string Id, string Title, Action Run, string? Problem = null, IReadOnlyList<KeyStroke>? Keys = null, bool StartsGroup = false)
{
    /// <summary>What <see cref="WheelSlice.Action" /> and <see cref="PanelAction.Binding" /> call it, so that both are known to be the same thing.</summary>
    public string Binding => $"script.{Id}";
}

/// <summary>Says what can be done where the mouse is: over nothing, over boxes, over a wire, or while one is pulled.</summary>
/// <remarks>The one place that decides it. The menu of the right mouse button shows it, and <see cref="WheelOffers" /> takes the same.</remarks>
internal sealed class Offers(Board board, ILocalizationManager? texts)
{
    /// <summary>What there is to do with what is selected, and with the drawing.</summary>
    /// <param name="at">Where the mouse is, in the drawing.</param>
    public IReadOnlyList<Offer> Of(Vector2 at)
    {
        if (board.Drawing is not { } drawing)
        {
            return [];
        }

        var locked = drawing.Damage;
        var list = new List<Offer>();
        if (board.Seen.Wire is { } wire)
        {
            list.Add(new Offer("cut_wire", Text("cut_wire", "Take the wire away"), () => board.Do(Hand.Cut(wire, board.Function)), locked, NodeKeys.Of(NodeOrder.Delete)));
        }
        else if (board.Seen.Selected.Count > 0)
        {
            var inside = board.Chosen is { } box && (box.Kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) || ScriptFiles.IsFunctionElsewhere(box.Kind, out _, out _)) ? box : null;
            if (inside != null)
            {
                list.Add(new Offer("open", Text("open", "Go inside"), () => board.GoInto(inside.Kind), null, [NodeKeys.Open]));
            }

            list.Add(new Offer("copy", Text("copy", "Copy"), Copy, null, NodeKeys.Of(NodeOrder.Copy)));
            list.Add(new Offer("duplicate", Text("duplicate", "Duplicate"), Duplicate, locked, NodeKeys.Of(NodeOrder.Duplicate)));
            list.Add(new Offer("disconnect", Text("disconnect", "Take all wires away"), Disconnect, locked));
            list.Add(new Offer("gather", Text("gather", "Make a function of it"), Gather, locked));
            list.Add(new Offer("comment", Text("comment", "Comment"), () => Comment(at), locked, NodeKeys.Of(NodeOrder.Frame)));
            list.Add(new Offer("delete", Text("delete", "Delete"), Delete, locked, NodeKeys.Of(NodeOrder.Delete)));
        }
        else
        {
            list.Add(new Offer("comment", Text("comment", "Comment"), () => Comment(at), locked, NodeKeys.Of(NodeOrder.Frame)));
        }

        var nothing = Text("nothing", "There is nothing.");
        list.Add(new Offer("paste", Text("paste", "Paste"), () => Paste(at), locked ?? (board.View.Copied == null ? nothing : null), NodeKeys.Of(NodeOrder.Paste), list.Count > 0));
        list.Add(new Offer("undo", drawing.Undo.LastOrDefault() is { } last ? Text("undo.what", "Undo: {0}", last.Label) : Text("undo", "Undo"), board.Undo, locked ?? (drawing.Undo.Count == 0 ? nothing : null), NodeKeys.Of(NodeOrder.Undo), true));
        list.Add(new Offer("redo", drawing.Redo.LastOrDefault() is { } next ? Text("redo.what", "Redo: {0}", next.Label) : Text("redo", "Redo"), board.Redo, locked ?? (drawing.Redo.Count == 0 ? nothing : null), NodeKeys.Of(NodeOrder.Redo)));
        list.Add(new Offer("tidy", Text("tidy", "Tidy up"), Tidy, locked));
        list.Add(new Offer("show_all", Text("show_all", "Show all"), () => board.Seen.ShowsAll = true, null, [NodeKeys.ShowAll]));
        return list;
    }

    public void Copy()
    {
        if (Selected() is { } piece)
        {
            board.View.Copied = piece;
        }
    }

    public void CutOut()
    {
        Copy();
        Delete();
    }

    public void Paste(Vector2? at)
    {
        if (board.View.Copied is { } piece)
        {
            Put(piece, at ?? board.Seen.Center);
        }
    }

    public void Duplicate()
    {
        if (Selected() is { } piece)
        {
            Put(piece, piece.Boxes.Select(box => box.Position).Concat(piece.Notes.Select(note => note.Position)).Aggregate(Vector2.Min) + new Vector2(24, 24));
        }
    }

    public void Delete()
    {
        if (board.Seen.Wire is { } wire)
        {
            board.Do(Hand.Cut(wire, board.Function));
            return;
        }

        var function = board.Function;
        // Where a function begins stays when something else goes too; alone, one is told why.
        var boxes = board.Seen.Selected.Select(board.BoxOf).OfType<ScriptBox>().ToList();
        List<ScriptChange> changes =
        [
            .. boxes.Where(box => box.Kind != ScriptKinds.Function || board.Seen.Selected.Count == 1).OrderBy(box => box.Name, StringComparer.Ordinal).Select(box => new RemoveScriptBox(box.Name, function)),
            .. board.Seen.Selected.Select(Board.NoteIn).OfType<string>().Order(StringComparer.Ordinal).Select(note => new RemoveScriptNote(note, function))
        ];
        board.Do(changes);
    }

    /// <summary>A comment around what is selected, or an empty one at the mouse.</summary>
    public void Comment(Vector2? at)
    {
        if (board.Drawing is not { } drawing)
        {
            return;
        }

        var shapes = NodeShape.Of(board.Editor.Graph(drawing, board.Function)).Where(shape => board.Seen.Selected.Contains(shape.Key)).Select(shape => shape.Value).ToList();
        var (from, size) = (at ?? board.Seen.Center, new Vector2(240, 140));
        if (shapes.Count > 0)
        {
            from = shapes.Select(shape => shape.Box.Position).Aggregate(Vector2.Min) - new Vector2(16, 34);
            size = shapes.Select(shape => shape.Box.Position + shape.Size).Aggregate(Vector2.Max) + new Vector2(16, 16) - from;
        }

        var name = ScriptNames.Free(drawing.Script, board.Function, "comment");
        if (board.Do(new AddScriptNote(Text("comment.new", "Comment"), from, size, name, board.Function)))
        {
            board.Select($"#{name}"); // Its text is the first thing in the Details.
        }
    }

    public void Tidy()
    {
        if (board.Do(new TidyScript(board.Function)))
        {
            board.Seen.ShowsAll = true;
        }
    }

    private void Disconnect()
    {
        var function = board.Function;
        var graph = board.Editor.Graph(board.Drawing!, function);
        board.Do([.. graph.Wires.Where(wire => board.Seen.Selected.Contains(wire.From.Box) || board.Seen.Selected.Contains(wire.To.Box)).Select(wire => Hand.Cut(wire, function))], Text("disconnect", "Take all wires away"));
    }

    public void Gather()
    {
        var script = board.Drawing!.Script;
        var wanted = Text("function.new", "Function");
        var name = ScriptNames.Free(wanted, taken => script.Functions.Any(function => function.Name == taken));
        var boxes = board.Seen.Selected.Where(id => board.BoxOf(id) != null).Order(StringComparer.Ordinal).ToArray();
        if (board.Do(new GatherScript(boxes, name, board.Function)))
        {
            board.Pick(new ScriptPick(name, true)); // To give it a better name in the Details.
        }
    }

    private ScriptPiece? Selected()
    {
        var names = board.Seen.Selected.Select(id => Board.NoteIn(id) ?? id).ToHashSet(StringComparer.Ordinal);
        return board.Drawing is { } drawing ? ScriptPiece.Of(drawing.Script, board.Function, names) : null;
    }

    private void Put(ScriptPiece piece, Vector2 at)
    {
        var (before, function) = (board.Drawing!.Script, board.Function);
        if (board.Do(new PasteScript(piece, at, function)))
        {
            var after = board.Drawing!.Script;
            board.Select([
                .. after.Boxes.Where(box => box.In == function && !ScriptNames.IsTaken(before, function, box.Name)).Select(box => box.Name),
                .. after.Notes.Where(note => note.In == function && !ScriptNames.IsTaken(before, function, note.Name)).Select(note => $"#{note.Name}")
            ]);
        }
    }

    private string Text(string name, string english, params object[] parts)
    {
        return texts.Text(name, english, parts);
    }
}
