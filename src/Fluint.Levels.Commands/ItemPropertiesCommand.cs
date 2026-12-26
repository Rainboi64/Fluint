//
// ItemPropertiesCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Properties;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[CommandThread(CommandThread.Caller)]
[Command("item-properties", "Lists everything that an object of the level has and that can be read or set: place, size, material, a light, a motor, a spring and what modules add, each with its value, kind, unit and range. " +
                            "The names are those of the operation set_properties and of the boxes get-property and set-property in scripts. Without objects: all properties that there are.",
    Access = CommandAccess.Read)]
public sealed class ItemPropertiesCommand(LevelWorkspace? workspace = null, ILevelEditor? editor = null, IItemProperties? properties = null, IPrefabs? prefabs = null, IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<ItemPropertiesCommand.Arguments>(workspace, prefabs, dispatcher)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var known = Need(properties);
        if (arguments.Objects.Length == 0)
        {
            var all = known.All.Where(IsWanted).Select(property => Describe(property, null)).ToList();
            return Answer(new { Properties = all }, Table(all));
        }

        var chosen = Need(editor).Find(Session, arguments.Objects);
        PointAt(chosen);
        var items = chosen.Select(entity => new LevelItem(Level, entity)).Select(item => new { item.Name, Properties = known.Of(item).Where(IsWanted).Select(property => Describe(property, item)).ToList() }).ToList();
        return Answer(new { Objects = items }, string.Join("\n\n", items.Select(item => $"{item.Name}\n{Table(item.Properties)}")));

        bool IsWanted(ItemProperty property)
        {
            return arguments.Search is not { Length: > 0 } search || property.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || property.Value.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                || property.Part.Contains(search, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static Line Describe(ItemProperty property, IItem? item)
    {
        var info = item == null ? property.Value : property.Of(item);
        return new Line(property.Name, item != null && property.Read(item) is { } value ? property.Write(value) : null, info.Expected, info.Unit, info.Description, property.IsMeasured ? "never" : property.WhyFixed == null ? "always" : "while the level stands still", property.WhyFixed);
    }

    private static string Table(IReadOnlyCollection<Line> lines)
    {
        var width = lines.Select(line => line.Name.Length).DefaultIfEmpty().Max();
        return lines.Count == 0 ? "Nothing fits." : string.Join('\n', lines.Select(line => $"{line.Name.PadRight(width)}  {line.Value ?? "-"}{(line.Unit == null ? "" : $" {line.Unit}")}  ({line.Expected}{(line.CanBeSet == "never" ? ", only to read" : "")})"));
    }

    /// <param name="Name">For scripts and set_properties.</param>
    /// <param name="Value">What it is in the level, as JSON. Null when the object does not have it.</param>
    /// <param name="Expected">What is allowed.</param>
    /// <param name="Unit">Its unit for this object.</param>
    /// <param name="Description">What it means.</param>
    /// <param name="CanBeSet">When it can be set.</param>
    /// <param name="WhyFixed">Why it cannot be set always.</param>
    public sealed record Line(string Name, string? Value, string Expected, string? Unit, string Description, string CanBeSet, string? WhyFixed);

    public sealed class Arguments
    {
        [Parameter("Names or ids of objects or joints; @selection for what is selected.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("Only properties with this in their name or part.")]
        public string? Search
        {
            get;
            init;
        }
    }
}
