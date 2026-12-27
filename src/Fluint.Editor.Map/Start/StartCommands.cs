//
// StartCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;

namespace Fluint.Editor.Map.Start;

/// <summary>What the commands of the start screen share.</summary>
public abstract class StartCommand<TArguments>(ModulePacket packet) : Command<TArguments> where TArguments : class
{
    private readonly InstancedView<IReadOnlyList<MapEditorScreen>> _screens = packet.ViewInstances<IReadOnlyList<MapEditorScreen>>(modules => [.. modules.OfType<MapEditorScreen>()]);

    private protected StartScreen Start => _screens.Value.Select(screen => screen.Map).FirstOrDefault(window => window != null)?.Start
                                           ?? throw new LevelEditException("not_open", "The map editor is not open.", "Start Fluint with a window.");

    public override CommandResult Run(TArguments arguments)
    {
        try
        {
            return CommandResult.Text(Do(arguments));
        }
        catch (LevelEditException exception)
        {
            return new CommandResult(CommandStatus.Failure, null, $"{exception.Message} {exception.Hint}".TrimEnd());
        }
    }

    protected abstract string Do(TArguments arguments);
}

[Command("start", "Lists what the start screen offers: what was open last, and the samples. Says whether it is shown now.", Access = CommandAccess.Read)]
public sealed class StartList(ModulePacket packet) : StartCommand<StartList.Arguments>(packet)
{
    protected override string Do(Arguments arguments)
    {
        var start = Start;
        List<string> lines = [start.IsOpen ? "The start screen is shown. It goes away by itself when a level is opened or changed." : "The start screen is not shown."];
        if (start.Kept.Shown.Count > 0)
        {
            lines.Add($"Unsaved work that a Fluint has left behind which ended unexpectedly: {string.Join("; ", start.Kept.Shown.Select(offer => $"{start.Kept.TitleOf(offer)}, {start.Kept.TimeOf(offer)}"))}. The command kept lists it, and kept-open opens it.");
        }

        Add("Last opened:", start.Door.Last);
        Add("Samples, of which a copy is opened:", start.Samples);
        return string.Join('\n', lines);

        void Add(string title, IReadOnlyList<StartEntry> entries)
        {
            if (entries.Count > 0)
            {
                lines.Add(title);
                lines.AddRange(entries.Select(entry => $"  {entry.Title}{(entry.Changed is { } time ? FormattableString.Invariant($"  {time:yyyy-MM-dd HH:mm}") : "")}{(entry.Hint != null ? $"  {entry.Hint}" : "")}{(entry.Problem != null ? $"  {entry.Problem}" : "")}"));
            }
        }
    }

    public sealed class Arguments;
}

[Command("start-show", "Shows the start screen, or hides it. What is open stays open behind it.", Access = CommandAccess.Write)]
public sealed class StartShow(ModulePacket packet, LevelWorkspace workspace) : StartCommand<StartShow.Arguments>(packet)
{
    protected override string Do(Arguments arguments)
    {
        if (arguments.Hide)
        {
            workspace.Start.Close();
            return "The start screen is not shown.";
        }

        Start.Show();
        return "The start screen is shown.";
    }

    public sealed class Arguments
    {
        [Parameter("True to hide it.")]
        public bool Hide { get; init; }
    }
}

[Command("start-open", "Opens something from the start screen: a level that was open last, or a copy of a sample.", Access = CommandAccess.Write)]
public sealed class StartOpen(ModulePacket packet) : StartCommand<StartOpen.Arguments>(packet)
{
    protected override string Do(Arguments arguments)
    {
        var start = Start;
        var name = arguments.Name.Trim();
        var all = start.Door.Last.Concat(start.Samples).ToList();
        var found = all.FirstOrDefault(entry => Same(entry.Title) || Same(entry.Hint) || Same(entry.Id))
                    ?? throw new LevelEditException("unknown", $"There is no \"{name}\" on the start screen.", $"There are: {string.Join(", ", all.Select(entry => entry.Title))}.");
        start.Run(found.Id);
        return $"{found.Title}{(found.IsSample ? ", a copy of the sample," : found.Hint != null ? $", {found.Hint}," : "")} is open, or will be in a moment.";

        bool Same(string? other)
        {
            return string.Equals(other, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    public sealed class Arguments
    {
        [Parameter("The name, as the command start lists it. The path of a level when two have the same name.")]
        public required string Name { get; init; }
    }
}
