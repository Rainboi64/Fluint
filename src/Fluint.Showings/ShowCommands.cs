//
// ShowCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Showings;

namespace Fluint.Showings;

/// <summary>What there is to show, and how a showing is written.</summary>
[Command("showings", "Lists what Fluint can show people about using it. With an id: all of that showing as JSON, as an example for the command show.", Access = CommandAccess.Read)]
public sealed class ShowingsCommand(IShowings? showings = null) : Command<ShowingsCommand.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        if (showings == null)
        {
            return CommandResult.Error("There is nothing to show here.");
        }

        if (arguments.Id is { } id)
        {
            return showings.All.FirstOrDefault(showing => showing.Id == id) is { } one ? CommandResult.Text(LevelJson.Serialize(one, true)) : CommandResult.Error($"There is no showing \"{id}\".");
        }

        var now = showings.Now is { } state ? $"\nNow: {state.Showing.Id}, {state.Phase.ToString().ToLowerInvariant()}, step {state.Step + 1} of {state.Showing.Steps.Count}." : "";
        return CommandResult.Text(string.Join('\n', showings.All.Select(showing => $"{showing.Id}  {showing.Title}")) + now);
    }

    public sealed class Arguments
    {
        [Parameter("The id of one of them.")]
        public string? Id
        {
            get;
            init;
        }
    }
}

/// <summary>How an agent shows something instead of only writing about it.</summary>
[Command("show", "Offers to show the person at the screen how something is done, with the real tools and keys in an example of its own. Give the id of a showing, or your own as JSON: " +
                 "title, answer, stage (operations as for level-edit; selected) and steps. A step has says, and any of: does (the id of an action from panel-wheel or a key binding; never a key), " +
                 "types, at [x,y,z], hand (points, click, double_click, drag, move), to, adds, scrolls. The command showings with an id shows an example. It plays when the person says yes.",
    Access = CommandAccess.Write)]
public sealed class ShowCommand(IShowings? showings = null) : Command<ShowCommand.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        if (showings == null)
        {
            return CommandResult.Error("There is nothing to show here.");
        }

        try
        {
            var showing = arguments switch
            {
                { Id: { } id, Showing: null } => showings.All.FirstOrDefault(one => one.Id == id) ?? throw new LevelEditException("not_found", $"There is no showing \"{id}\".", "The command showings lists them."),
                { Id: null, Showing: { } json } => LevelJson.Deserialize<Showing>(Read(json)),
                _ => throw new LevelEditException("what", "Give either an id or a showing of your own.")
            };
            if (showings.WhyNot() is { } reason)
            {
                return CommandResult.Error(reason);
            }

            var caller = Context.Caller;
            showings.Offer(caller.Kind == CommandCallerKind.Agent ? showing with { By = caller.Name } : showing with { By = null });
            return CommandResult.Text($"The person is asked whether they want to see \"{showing.Title}\". The command showings says how far it is.");
        }
        catch (LevelEditException exception)
        {
            return CommandResult.Error(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}");
        }
        catch (JsonException exception)
        {
            return CommandResult.Error($"This is no showing: {exception.Message}");
        }
    }

    // Nobody has to think of an id for something that is shown once, and operations are written as everywhere.
    private static string Read(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject showing)
        {
            throw new JsonException("It has to be an object.");
        }

        showing["id"] ??= "own";
        if (showing["stage"] is JsonObject stage && stage["operations"] is (JsonObject or JsonArray) and var operations)
        {
            stage["operations"] = operations.ToJsonString();
        }

        return showing.ToJsonString();
    }

    public sealed class Arguments
    {
        [Parameter("The id of a showing that is there already.")]
        public string? Id
        {
            get;
            init;
        }

        [Parameter("A showing of your own.", Json = true)]
        public string? Showing
        {
            get;
            init;
        }
    }
}
