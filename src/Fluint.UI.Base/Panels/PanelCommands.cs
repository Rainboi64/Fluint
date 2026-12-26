//
// PanelCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>What the commands for panels share: a refusal is an answer, and a control always looks the same.</summary>
/// <remarks>
///     They run on the main thread, between two frames. A panel therefore runs inside the command, as the one who called it: a
///     command that a panel runs through <see cref="ICommandRunner" /> when an agent presses a button is checked for that agent.
/// </remarks>
public abstract class PanelCommand<TArguments> : Command<TArguments> where TArguments : class
{
    public sealed override CommandResult Run(TArguments arguments)
    {
        try
        {
            return Answer(arguments);
        }
        catch (PanelException exception)
        {
            return CommandResult.Error(exception.Message);
        }
    }

    protected abstract CommandResult Answer(TArguments arguments);

    /// <summary>Only what there is something to say about, because an agent pays for every word.</summary>
    internal static Dictionary<string, object> Describe(PanelControl control)
    {
        var data = new Dictionary<string, object> { ["kind"] = CommandNaming.ToSnakeCase(control.Kind.ToString()) };
        if (control.Id == null)
        {
            data["text"] = control.Label;
            return data;
        }

        data["id"] = control.Id;
        data["label"] = control.Label;
        Add("value", control.Value);
        Add("min", control.Min);
        Add("max", control.Max);
        Add("unit", control.Unit);
        Add("whole_number", control.IsWholeNumber ? true : null);
        Add("choices", control.Choices);
        Add("allows_other", control.AllowsOther ? true : null);
        Add("depth", control.Depth > 0 ? control.Depth : null);
        Add("selected", control.IsSelected ? true : null);
        Add("expanded", control.IsExpanded);
        Add("icon", control.Look?.Icon?.Name);
        Add("faded", control.Look?.IsFaded == true ? true : null);
        Add("mark", control.Look?.Mark?.Text);
        Add("note", control.Look?.Note);
        Add("end", control.Look?.End);
        Add("keys", control.Look?.Keys is { Count: > 0 } keys ? keys : null);
        Add("swatch", control.Look?.Swatch is { } swatch ? $"#{swatch:X6}" : null);
        Add("button", control.Look?.Button?.Label);
        Add("hint", control.Hint);
        Add("offers", control.Offers is { } item ? $"{item.Kind} {item.Value}" : null);
        Add("takes_drops", control.TakesDrops ? true : null);
        data["enabled"] = control.IsEnabled;
        Add("person_only", control.IsPersonOnly ? true : null);
        return data;

        void Add(string name, object? value)
        {
            if (value != null)
            {
                data[name] = value;
            }
        }
    }

    /// <summary>What became of the control that was used, and the problem if the panel has one now.</summary>
    protected static CommandResult Outcome(PanelContent content, string control, string text)
    {
        var after = content.Controls.FirstOrDefault(item => item.Id == control);
        return content.Panel.Problem is { } problem
            ? CommandResult.Error($"{text} But the panel cannot be shown now: {problem}")
            : CommandResult.Ok(new { control = after == null ? null : Describe(after) }, after == null ? $"{text} It is not in the panel any more." : text);
    }
}

[Command("panels", "Lists the panels of the editor, also those that are not on the screen. Read one with panel-read.", Access = CommandAccess.Read)]
public sealed class PanelsCommand(IPanelHost host) : PanelCommand<NoArguments>
{
    protected override CommandResult Answer(NoArguments arguments)
    {
        var panels = host.Panels.Select(panel =>
        {
            var data = new Dictionary<string, object> { ["id"] = panel.Id, ["title"] = panel.Title };
            if (panel.Problem is { } problem)
            {
                data["problem"] = problem;
            }

            if (panel.Variants.Count > 0)
            {
                data["shows"] = panel.Variants.Select(variant => variant.Id).ToList(); // What panel-show takes.
            }

            if (panel.AllowsCopies)
            {
                data["allows_copies"] = true;
            }

            return data;
        }).ToList();
        return CommandResult.Ok(new { panels });
    }
}

[Command("panel-read", "Shows what is in a panel now: its texts and its controls with id, kind, label, value and limits. It works for a panel that is not on " +
                       "the screen too. Change a value with panel-set and press a button with panel-press. A control with person_only is for " +
                       "the person at the screen, and one with enabled=false for nobody.", Access = CommandAccess.Read)]
public sealed class PanelReadCommand(IPanelHost host) : PanelCommand<PanelReadCommand.Arguments>
{
    /// <summary>How many controls one answer has at most.</summary>
    public const int Most = 100;

    protected override CommandResult Answer(Arguments arguments)
    {
        var content = host.Read(arguments.Panel);
        var found = content.Controls.Where(control => arguments.Find is not { Length: > 0 } word
                                                      || control.Label.Contains(word, StringComparison.OrdinalIgnoreCase)
                                                      || control.Id?.Contains(word, StringComparison.OrdinalIgnoreCase) == true).ToList();
        var shown = found.Skip(Math.Max(arguments.Skip, 0)).Take(Most).ToList();
        var data = new Dictionary<string, object>
        {
            ["panel"] = content.Panel.Id, ["title"] = content.Panel.Title, ["controls"] = shown.Select(Describe).ToList()
        };
        if (content.Panel.Problem is { } problem)
        {
            data["problem"] = problem;
        }

        if (shown.Count < found.Count)
        {
            data["total"] = found.Count;
        }

        return CommandResult.Ok(data);
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel, from the command panels.")]
        public required string Panel
        {
            get;
            init;
        }

        [Parameter("Only what has this in its id or label, for a long list.")]
        public string? Find
        {
            get;
            init;
        }

        [Parameter("Leaves out this many at the start. An answer has at most 100, and says how many there are in total when there are more.")]
        public int Skip
        {
            get;
            init;
        }
    }
}

[Command("panel-set", "Gives a control in a panel a new value, within the same limits as for a person. The panel does what it would do for a person, and the " +
                      "screen shows it on the next frame. A control with person_only refuses.", Access = CommandAccess.Write)]
public sealed class PanelSetCommand(IPanelHost host) : PanelCommand<PanelSetCommand.Arguments>
{
    protected override CommandResult Answer(Arguments arguments)
    {
        return Outcome(host.Set(arguments.Panel, arguments.Control, arguments.Value), arguments.Control, $"Set {arguments.Control}.");
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel.")]
        public required string Panel
        {
            get;
            init;
        }

        [Parameter("The id of the control, from panel-read.")]
        public required string Control
        {
            get;
            init;
        }

        [Parameter("The new value as text, for example 7.5, true or Oak.", Rest = true)]
        public required string Value
        {
            get;
            init;
        }
    }
}

[Command("panel-press", "Presses a button in a panel, clicks a row of a list, or chooses a menu item, as a person would. A control with person_only refuses.",
    Access = CommandAccess.Write)]
public sealed class PanelPressCommand(IPanelHost host) : PanelCommand<PanelPressCommand.Arguments>
{
    protected override CommandResult Answer(Arguments arguments)
    {
        return Outcome(host.Press(arguments.Panel, arguments.Control, arguments.Action), arguments.Control, $"Pressed {arguments.Control}.");
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel.")]
        public required string Panel
        {
            get;
            init;
        }

        [Parameter("The id of the button, row or menu item, from panel-read.")]
        public required string Control
        {
            get;
            init;
        }

        [Parameter("Only for a row: select it, add it to the selection, extend the selection to it, activate it (a double click), toggle what is below it, press its button, or right-click it (menu), which selects it; the items of the menu are controls of their own.")]
        public RowAction Action
        {
            get;
            init;
        } = RowAction.Select;
    }
}

[Command("panel-drop", "Drags what one control offers to another one that takes_drops, also in another panel, as a person would with the mouse: a file " +
                       "onto a folder or into a view. A control with person_only refuses.", Access = CommandAccess.Write)]
public sealed class PanelDropCommand(IPanelHost host) : PanelCommand<PanelDropCommand.Arguments>
{
    protected override CommandResult Answer(Arguments arguments)
    {
        if (arguments.X == null != (arguments.Y == null))
        {
            throw new PanelException("Give both x and y, or neither.");
        }

        Vector2? position = arguments is { X: { } x, Y: { } y } ? new Vector2(x, y) : null;
        return Outcome(host.Drop(arguments.Panel, arguments.Control, arguments.ToPanel ?? arguments.Panel, arguments.ToControl, position), arguments.ToControl,
            $"Dropped {arguments.Control} on {arguments.ToControl}.");
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel with the control that offers something.")]
        public required string Panel
        {
            get;
            init;
        }

        [Parameter("The id of that control, from panel-read.")]
        public required string Control
        {
            get;
            init;
        }

        [Parameter("The id of the control it is dropped on.")]
        public required string ToControl
        {
            get;
            init;
        }

        [Parameter("The panel of that control. The same one when left out.")]
        public string? ToPanel
        {
            get;
            init;
        }

        [Parameter("How far from the left edge of that control, in points. The middle or whatever suits it when left out.")]
        public float? X
        {
            get;
            init;
        }

        [Parameter("How far from its upper edge.")]
        public float? Y
        {
            get;
            init;
        }
    }
}

[Command("panel-wheel", "Shows what the wheel offers the person in a panel now, clockwise from the top: what fits to what is selected there or to the tool in their hand, what is behind " +
                        "each slice, which keys lead there one after the other, and why something cannot be done. " +
                        "To show a person how to do something, tell them these keys. An agent does the same things with the commands for them.", Access = CommandAccess.Read)]
public sealed class PanelWheelCommand(IPanelHost host, IWheel wheel) : PanelCommand<PanelWheelCommand.Arguments>
{
    protected override CommandResult Answer(Arguments arguments)
    {
        var panel = host.Find(arguments.Panel) ?? throw new PanelException($"There is no panel \"{arguments.Panel}\". The command panels lists them.");
        var (content, ways) = (host.WheelOf(panel.Id), wheel.WaysIn(panel.Id));
        var slices = content.First.OrderBy(slice => slice.IsAside).Select(slice =>
        {
            var data = Of(slice, content.BehindOf(slice.Id).Count == 0 ? null : slice.Id);
            data["place"] = slice.IsAside ? "below" : CommandNaming.ToSnakeCase(slice.Place!.Value.ToString());
            if (content.BehindOf(slice.Id) is { Count: > 0 } behind)
            {
                data["behind"] = behind.Select(other => Of(other, slice.Id)).ToList();
            }

            return data;
        }).ToList();
        return CommandResult.Ok(new { panel = panel.Id, @for = content.Title, slices }, slices.Count == 0 ? "The wheel has nothing for this panel now." : null);

        Dictionary<string, object> Of(WheelSlice slice, string? parent)
        {
            var data = new Dictionary<string, object> { ["id"] = slice.Id, ["title"] = slice.Title };
            // Nothing leads to a slice that others are behind but its first letter.
            if (ways.FirstOrDefault(way => way.Slice.Id == slice.Id && way.Slice.Behind == slice.Behind) is { } way)
            {
                data["keys"] = way.Keys;
            }
            else if (parent == slice.Id && ways.FirstOrDefault(way => content.BehindOf(slice.Id).Contains(way.Slice)) is { } through)
            {
                data["keys"] = through.Keys.Take(through.Keys.Count - 1).ToList();
            }

            if (slice.Shortcut is { } shortcut)
            {
                data["shortcut"] = shortcut;
            }

            if (slice.IsSet == true)
            {
                data["is_set"] = true;
            }

            if (slice.Problem is { } problem)
            {
                data["problem"] = problem;
            }

            return data;
        }
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel, from the command panels, such as map.view#2.")]
        public required string Panel
        {
            get;
            init;
        }
    }
}

[Command("panel-keys", "Shows what every key does while a panel has the keyboard now: with what is selected, the tool in the person's hand and Edit mode. The same as the drawn keyboard that the " +
                       "person sees with the key in \"shown_with\". A key in \"clashes\" means two things at once, which is a mistake in Fluint. " +
                       "To show a person how to do something, tell them these keys.", Access = CommandAccess.Read)]
public sealed class PanelKeysCommand(IPanelHost host) : PanelCommand<PanelKeysCommand.Arguments>
{
    protected override CommandResult Answer(Arguments arguments)
    {
        var panel = host.Find(arguments.Panel) ?? throw new PanelException($"There is no panel \"{arguments.Panel}\". The command panels lists them.");
        var actions = host.ActionsOf(panel.Id);
        var content = new KeyMapContent(actions);
        // What works now stands first, and what is for this moment before the rest.
        var keys = actions.Where(action => action.Keys.Count > 0).OrderBy(action => action.Problem != null).ThenBy(action => action.Condition != null).ThenBy(action => !action.IsForNow).Select(action =>
        {
            var data = new Dictionary<string, object> { ["keys"] = action.Keys.Select(stroke => stroke.Name).ToList(), ["does"] = action.Title, ["for_now"] = action.IsForNow };
            if (action.Condition is { } condition)
            {
                data["condition"] = condition;
            }

            if (action.Problem is { } problem)
            {
                data["problem"] = problem;
            }

            return data;
        }).ToList();
        return CommandResult.Ok(new
        {
            panel = panel.Id, @for = host.WheelOf(panel.Id).Title, shown_with = actions.FirstOrDefault(action => action.Id == "keys")?.Keys.FirstOrDefault()?.Name, keys,
            clashes = content.Clashes.Select(use => new { key = KeyStroke.Of(use.Does[0].Keys.First(stroke => KeyMapContent.PlaceOf(stroke) == (use.Modifiers, use.Key)).Keys).Name, does = use.Does.Select(action => action.Title) }).ToList()
        });
    }

    public sealed class Arguments
    {
        [Parameter("The id of the panel, from the command panels, such as map.view#2 or script.")]
        public required string Panel
        {
            get;
            init;
        }
    }
}
