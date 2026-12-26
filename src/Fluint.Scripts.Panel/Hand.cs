//
// Hand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>Turns what somebody does in the drawing into changes of the script, and has the menus that open there.</summary>
internal sealed class Hand(Board board, Offers offers, ILocalizationManager? texts)
{
    /// <summary>What a variable of the list is while it is dragged.</summary>
    public const string Variable = "script.variable";

    /// <summary>What a function of the list is while it is dragged.</summary>
    public const string Function = "script.function";

    private const string Read = "read";
    private const string Write = "set";
    private const string More = "increase";

    private Vector2? _at;
    private Func<ScriptChoice, bool>? _only;
    private string? _dropped;
    private Menu _opens;
    private NodeEnd? _pulled;

    private enum Menu
    {
        None,
        Add,
        Things,
        Variable
    }

    /// <summary>Opens the list of boxes, all of them or only some, for a place in the drawing.</summary>
    public void Search(Vector2? at, Func<ScriptChoice, bool>? only = null)
    {
        (_opens, _pulled, _at, _only) = (Menu.Add, null, at, only);
    }

    /// <summary>Adds a box at a place in the drawing.</summary>
    public void Put(string kind, Vector2? at)
    {
        _at = at;
        Add(kind, null);
        LetGo();
    }

    public void LetGo()
    {
        (_opens, _pulled, _at, _dropped, _only) = (Menu.None, null, null, null, null);
    }

    public void Do(IReadOnlyList<NodeAction> actions)
    {
        foreach (var action in actions)
        {
            if (board.Drawing == null)
            {
                return;
            }

            Do(action);
        }
    }

    private void Do(NodeAction action)
    {
        var function = board.Function;
        switch (action)
        {
            case NodeSelected:
                board.Forget();
                board.ShowSelected();
                break;
            case NodeMoved moved:
                board.Do([.. moved.To.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => Board.NoteIn(pair.Key) is { } note ? (ScriptChange)new SetScriptNote(note, At: pair.Value, In: function) : new MoveScriptBox(pair.Key, pair.Value, function))]);
                break;
            case NodeResized resized when Board.NoteIn(resized.Frame) is { } note:
                board.Do(new SetScriptNote(note, Size: resized.Size, In: function));
                break;
            case NodeConnected connected:
                board.Do(connected.Instead is { } old ? [Cut(old, function), Connect(connected.Wire, function)] : [Connect(connected.Wire, function)]);
                break;
            case NodeCut cut:
                board.Do(Cut(cut.Wire, function));
                break;
            case NodeTyped typed:
                Type(typed.Box, typed.Pin, typed.Json, typed.IsContinuing);
                break;
            case NodeOpened opened when board.BoxOf(opened.Box) is { } box:
                board.GoInto(box.Kind);
                break;
            case NodePulled pulled:
                (_opens, _pulled, _at, _only) = (Menu.Add, pulled.From, pulled.At, null);
                break;
            case NodeWanted wanted:
                Search(wanted.At);
                break;
            case NodeAsked asked:
                (_opens, _at) = (Menu.Things, asked.At);
                break;
            case NodeOrdered ordered:
                Obey(ordered);
                break;
        }
    }

    private void Obey(NodeOrdered order)
    {
        switch (order.What)
        {
            case NodeOrder.Delete:
                offers.Delete();
                break;
            case NodeOrder.Copy:
                offers.Copy();
                break;
            case NodeOrder.Cut:
                offers.CutOut();
                break;
            case NodeOrder.Paste:
                offers.Paste(order.At);
                break;
            case NodeOrder.Duplicate:
                offers.Duplicate();
                break;
            case NodeOrder.Undo:
                board.Undo();
                break;
            case NodeOrder.Redo:
                board.Redo();
                break;
            case NodeOrder.Frame:
                offers.Comment(order.At);
                break;
            case NodeOrder.Leave when board.View.Trail.Count > 1:
                board.GoTo(board.View.Trail.Count - 2);
                break;
        }
    }

    /// <summary>Takes over what was typed on a pin or in the Details. An empty field means what the box has by itself.</summary>
    public void Type(string name, string pin, string json, bool isContinuing)
    {
        if (board.BoxOf(name) is not { } box)
        {
            return;
        }

        var type = board.Drawing!.Reading.PinsOf(box)?.Inputs.FirstOrDefault(input => input.Name == pin)?.Type ?? ScriptInput.Any;
        var isEmpty = PanelValues.TextOf(json).Trim().Length == 0 && type != ScriptTypes.Text.Name;
        board.Drag($"{board.Function}/{name}.{pin}", isEmpty ? new SetScriptBox(name, Unset: [pin], In: board.Function) : new SetScriptBox(name, PropertyMap.Empty.With(pin, ScriptFields.Read(type, json)), In: board.Function),
            isContinuing);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Menus
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Shows the menus. After the drawing, so that Esc and a click elsewhere only close them.</summary>
    public void Draw(IPanelUi ui)
    {
        var opens = _opens;
        _opens = Menu.None;
        if (board.Drawing is not { } drawing)
        {
            return;
        }

        // An agent has pulled no wire, so it can add everything.
        var pulled = Board.IsForAgent ? null : _pulled;
        if (ui.Menu("add", opens == Menu.Add, () => Items(drawing, pulled), pulled == null ? texts.Text("add.search", "Find a box") : texts.Text("add.search.fits", "Find a box that fits")) is { } kind)
        {
            Add(kind, pulled);
            LetGo();
        }

        if (ui.Menu("menu", opens == Menu.Things, () => [.. ThingsAt().Select(offer => new PanelMenuItem(offer.Id, offer.Title, offer.Keys is [var usual, ..] ? usual.Name : "", offer.Problem == null, offer.StartsGroup) { Hint = offer.Problem })]) is { } thing)
        {
            if (ThingsAt().FirstOrDefault(offer => offer.Id == thing) is { } chosen)
            {
                chosen.Run();
            }
        }

        if (ui.Menu("variable", opens == Menu.Variable, () => _dropped == null ? [] : [.. Ways(drawing, _dropped)]) is { } way && _dropped is { } dropped)
        {
            Add((way == Read ? ScriptKinds.Get : way == Write ? ScriptKinds.Set : ScriptKinds.Increase) + dropped, null);
            LetGo();
        }
    }

    /// <summary>Everything that can be done at the mouse, with adding a box as the first.</summary>
    private IReadOnlyList<Offer> ThingsAt()
    {
        return [new Offer("add", texts.Text("add", "Add a box"), () => (_opens, _pulled, _only) = (Menu.Add, null, null), board.Drawing?.Damage, [NodeKeys.Add]), .. offers.Of(_at ?? board.Seen.Center)];
    }

    /// <summary>What the keys do now, for <see cref="IEditorPanel.ActionsOf" />.</summary>
    public IEnumerable<PanelAction> Actions()
    {
        if (board.Drawing is not { } drawing || board.View.Drawing is not { } seen)
        {
            yield break;
        }

        var isSelected = seen.Selected.Count > 0 || seen.Wire != null;
        foreach (var offer in ThingsAt().Where(offer => offer.Keys != null))
        {
            yield return new PanelAction(offer.Binding, offer.Title, offer.Run)
            {
                Binding = offer.Binding, Keys = offer.Keys!, Problem = offer.Problem, IsForNow = isSelected && offer.Id is not ("add" or "paste" or "undo" or "redo" or "show_all"),
                Short = offer.Id switch { "undo" => texts.Text("undo", "Undo"), "redo" => texts.Text("redo", "Redo"), "cut_wire" => texts.Text("delete", "Delete"), _ => null }
            };
        }

        if (seen.Selected.Count > 0)
        {
            yield return new PanelAction("script.cut", texts.Text("cut", "Cut"), offers.CutOut) { Keys = NodeKeys.Of(NodeOrder.Cut), Problem = drawing.Damage, IsForNow = true };
        }

        if (board.View.Trail.Count > 1)
        {
            // With one box selected the same key goes into that.
            var isBox = seen.Selected.Count == 1 && board.BoxOf(seen.Selected.First()) != null;
            yield return new PanelAction("script.leave", texts.Text("leave", "Back out"), () => Obey(new NodeOrdered(NodeOrder.Leave)))
            {
                IsForNow = true, Keys = [.. NodeKeys.Of(NodeOrder.Leave).Where(stroke => !isBox || stroke.Keys.Count > 1)]
            };
        }

        yield return new PanelAction("script.select_all", texts.Text("select_all", "Select all"), () => board.Select([.. NodeShape.Of(board.Editor.Graph(drawing, board.Function)).Keys])) { Keys = [NodeKeys.SelectAll] };
        yield return new PanelAction("script.select_nothing", texts.Text("select_nothing", "Select nothing"), () => board.Select()) { Keys = [NodeKeys.Nothing], Short = texts.Text("select_nothing.short", "Let go") };
    }

    private IReadOnlyList<PanelMenuItem> Items(ScriptDrawing drawing, NodeEnd? pulled)
    {
        var items = new List<PanelMenuItem>();
        var group = "";
        foreach (var choice in board.Editor.Choices(drawing, board.Function, pulled).Where(choice => _only?.Invoke(choice) != false))
        {
            items.Add(new PanelMenuItem(choice.Kind, choice.Title, choice.Group, true, group.Length > 0 && group != choice.Group) { Hint = choice.About.Length > 0 ? choice.About : null, Words = choice.Words });
            group = choice.Group;
        }

        return items;
    }

    private IEnumerable<PanelMenuItem> Ways(ScriptDrawing drawing, string variable)
    {
        yield return new PanelMenuItem(Read, texts.Text("variable.get", "Get {0}", variable));
        yield return new PanelMenuItem(Write, texts.Text("variable.set", "Set {0}", variable));
        if (drawing.Script.Variables.FirstOrDefault(known => known.Name == variable) is { } known && ScriptTypes.Find(known.Type)?.IsNumber == true)
        {
            yield return new PanelMenuItem(More, texts.Text("variable.increase", "Increase {0}", variable));
        }
    }

    /// <summary>What happens when a variable or a function of the list is dropped on the drawing.</summary>
    public void Accept(IPanelUi ui)
    {
        if (ui.Accept(held => held.Item.Kind switch
            {
                Variable => new DropAnswer(texts.Text("drop.variable", "Get or set {0} here", held.Item.Value), board.Drawing?.Damage != null),
                Function => new DropAnswer(texts.Text("drop.function", "Call {0} here", held.Item.Value), board.Drawing?.Damage != null),
                _ => null
            }) is not { } drop)
        {
            return;
        }

        _at = drop.Position is { } position ? board.Seen.ToDrawing(position) : null;
        if (drop.Item.Kind == Function)
        {
            Add(ScriptKinds.Call + drop.Item.Value, null);
        }
        else if (Board.IsForAgent)
        {
            Add(ScriptKinds.Get + drop.Item.Value, null); // It cannot be asked. For the others it has script-edit.
        }
        else
        {
            (_opens, _dropped) = (Menu.Variable, drop.Item.Value);
        }
    }

    /// <summary>Adds a box and, when it came from a wire that was let go there, connects it.</summary>
    private void Add(string kind, NodeEnd? pulled)
    {
        var drawing = board.Drawing!;
        var function = board.Function;
        var name = ScriptNames.For(drawing.Script, function, kind);
        var at = _at;
        List<ScriptChange> changes = [];
        if (pulled is { } end && board.Editor.Choices(drawing, function, end).FirstOrDefault(choice => choice.Kind == kind) is { } choice)
        {
            // So that the box is where the wire was let go, on the side that it comes from.
            at -= new Vector2(end.IsOutput ? 0 : 110, NodeShape.TitleHeight + NodeShape.RowHeight / 2);
            var isOrder = end.Pin.StartsWith('@');
            var other = new NodeEnd(name, isOrder ? "@" + choice.Pin : choice.Pin, !end.IsOutput);
            changes.Add(Connect(end.IsOutput ? new NodeWire(end, other) : new NodeWire(other, end), function));
        }

        changes.Insert(0, new AddScriptBox(kind, name, at is { } place ? new Vector2(MathF.Round(place.X / 2) * 2, MathF.Round(place.Y / 2) * 2) : null, In: function));
        if (board.Do(changes))
        {
            board.Select(name);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Wires
    // ---------------------------------------------------------------------------------------------------------

    public static ConnectScript Connect(NodeWire wire, string function)
    {
        var (from, to) = EndsOf(wire);
        return new ConnectScript(from, to, function);
    }

    public static CutScript Cut(NodeWire wire, string function)
    {
        var (from, to) = EndsOf(wire);
        return new CutScript(from, to, function);
    }

    /// <summary>The ends as a change has them: a white wire leads to a box, and a coloured one to a pin.</summary>
    private static (string From, string To) EndsOf(NodeWire wire)
    {
        var pin = wire.From.Pin.TrimStart('@');
        return (pin.Length == 0 ? wire.From.Box : $"{wire.From.Box}.{pin}", wire.From.Pin.StartsWith('@') ? wire.To.Box : $"{wire.To.Box}.{wire.To.Pin}");
    }
}
