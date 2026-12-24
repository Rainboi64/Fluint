//
// ShareCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Multiplayer;

namespace Fluint.Multiplayer.Commands;

/// <summary>What the commands for a shared level have in common.</summary>
/// <param name="workspace">Optional like all modules a command needs: one that cannot be built would take all others down.</param>
/// <param name="multiplayer">Shares the level.</param>
public abstract class ShareCommand<TArguments>(LevelWorkspace? workspace, IMultiplayer? multiplayer) : Command<TArguments> where TArguments : class
{
    protected LevelWorkspace Workspace => workspace ?? throw NotLoaded("levels");

    protected IMultiplayer Multiplayer => multiplayer ?? throw NotLoaded("multiplayer");

    protected bool IsAgent => Context.Caller.Kind == CommandCallerKind.Agent;

    public sealed override CommandResult Run(TArguments arguments)
    {
        try
        {
            return Execute(arguments);
        }
        catch (LevelEditException exception)
        {
            var error = LevelError.From(exception);
            return new CommandResult(CommandStatus.Failure, ToData(new { error }), error.Hint == null ? error.Message : $"{error.Message} {error.Hint}");
        }
    }

    protected abstract CommandResult Execute(TArguments arguments);

    protected static CommandResult Answer(object data, string message)
    {
        return new CommandResult(CommandStatus.Success, ToData(data), message);
    }

    protected string NameOrDefault(string? name)
    {
        return string.IsNullOrWhiteSpace(name) ? Workspace.Map.User : name;
    }

    private static JsonElement ToData(object data)
    {
        return JsonDocument.Parse(LevelJson.Serialize(data)).RootElement;
    }

    private static LevelEditException NotLoaded(string what)
    {
        return new LevelEditException("not_loaded", $"This program has no {what}.");
    }
}

[Command("share-host", "Lets other people join the current level, from another Fluint on this computer. Shows the invitation to give them. " +
                       "Everybody who joins can only look until share-allow says otherwise. For the person only.",
    Access = CommandAccess.Dangerous)]
public sealed class ShareHost(LevelWorkspace? workspace = null, IMultiplayer? multiplayer = null)
    : ShareCommand<ShareHost.Arguments>(workspace, multiplayer)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var level = Workspace.Current ?? throw new LevelEditException("no_level", "No level is open.", "Use level-new or level-open first.");
        var invitation = Multiplayer.Host(level, NameOrDefault(arguments.Name), arguments.Port);
        return Answer(new { invitation }, $"The level is shared. Others join with: share-join {invitation}");
    }

    public sealed class Arguments
    {
        [Parameter("What the others see as your name. Left out: your user name on this computer.")]
        public string? Name
        {
            get;
            init;
        }

        [Parameter("Where to listen. 0 takes any free port.", Minimum = 0, Maximum = 65535)]
        public int Port
        {
            get;
            init;
        }
    }
}

// Waits for the other program while the main thread puts the level together.
[Command("share-join", "Joins a level that somebody shares from another Fluint on this computer, and opens it.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public sealed class ShareJoin(LevelWorkspace? workspace = null, IMultiplayer? multiplayer = null)
    : ShareCommand<ShareJoin.Arguments>(workspace, multiplayer)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var level = Multiplayer.JoinAsync(arguments.Invitation, NameOrDefault(arguments.Name)).GetAwaiter().GetResult();
        return Answer(new { objects = level.Registry.EntityCount }, "You are in. The host decides whether you can also build; share-people shows it.");
    }

    public sealed class Arguments
    {
        [Parameter("What share-host showed, like 127.0.0.1:47123/K7QF2-9XHBD.")]
        public required string Invitation
        {
            get;
            init;
        }

        [Parameter("What the others see as your name. Left out: your user name on this computer.")]
        public string? Name
        {
            get;
            init;
        }
    }
}

[Command("share-leave", "Leaves a shared level, which closes it here unless the host allows copies. The host uses it to stop sharing.",
    Access = CommandAccess.Dangerous)]
public sealed class ShareLeave(LevelWorkspace? workspace = null, IMultiplayer? multiplayer = null)
    : ShareCommand<NoArguments>(workspace, multiplayer)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var sharing = Multiplayer.Document?.Sharing ?? Workspace.Current?.Sharing;
        var unconfirmed = sharing?.Unconfirmed ?? 0;
        var wasHost = sharing?.Me == LevelSharing.HostNumber;
        Multiplayer.Leave();
        return Answer(new { unconfirmed }, wasHost ? "The level is no longer shared."
            : unconfirmed == 0 ? "You left the level."
            : $"You left the level. {unconfirmed} of your changes had not been confirmed yet.");
    }
}

[Command("share-people", "Who is in the shared level, what they may do and what they hold, and the latest messages for you.", Access = CommandAccess.Read)]
public sealed class SharePeople(LevelWorkspace? workspace = null, IMultiplayer? multiplayer = null)
    : ShareCommand<NoArguments>(workspace, multiplayer)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var document = Multiplayer.Document ?? Workspace.Current;
        if (document?.Sharing is not { } sharing)
        {
            return Answer(new { state = "alone" }, "No level is shared.");
        }

        var people = sharing.People.Select(person => new
        {
            person.Number, person.Name, person.Color, You = person.Number == sharing.Me,
            Access = person.AccessOf(false), Agents = person.AccessOf(true),
            person.Presence, person.AgentPresence
        }).ToList();
        var holds = sharing.Holds.Values.OrderBy(hold => hold.Object).Select(hold => new
        {
            hold.Object, Name = document.Registry.TryGetEntity(hold.Object, out var entity) ? document.NameOf(entity) : null, By = sharing.NameOf(hold)
        }).ToList();
        var caller = Context.Caller.ToString();
        var notices = sharing.Notices.Where(notice => notice.Session == null || notice.Session.User == caller || !IsAgent).Select(notice => notice.Text).ToList();
        var isHosting = sharing is { Me: LevelSharing.HostNumber, IsActive: true };
        var invitation = isHosting && !IsAgent ? Multiplayer.Invitation : null; // It would let an agent bring in others.

        var lines = people.Select(person =>
                $"{person.Number}  {person.Name}{(person.You ? " (you)" : "")}: {Word(person.Access)}, agents {Word(person.Agents)}")
            .Concat(holds.Select(hold => $"{hold.By} holds {hold.Name ?? hold.Object.ToString()}"))
            .Concat(sharing.Unconfirmed > 0 ? [$"{sharing.Unconfirmed} of your changes are not confirmed yet."] : [])
            .Concat(notices.TakeLast(5).Select(notice => $"- {notice}"))
            .Concat(invitation == null ? [] : [$"Others join with: share-join {invitation}"]);
        return Answer(new
        {
            sharing.State, people, holds, sharing.Unconfirmed, Copies = sharing.AllowsCopies, notices, invitation
        }, string.Join('\n', lines));

        static string Word(LevelAccess access)
        {
            return access == LevelAccess.Build ? "can build" : "can look";
        }
    }
}

[Command("share-allow", "Decides what somebody in your shared level may do: look or build. For the person who hosts only.", Access = CommandAccess.Dangerous)]
public sealed class ShareAllow(LevelWorkspace? workspace = null, IMultiplayer? multiplayer = null)
    : ShareCommand<ShareAllow.Arguments>(workspace, multiplayer)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Multiplayer.Allow(arguments.Person, arguments.Access, arguments.Agents);
        var person = Multiplayer.Document?.Sharing?.Find(arguments.Person);
        var what = arguments.Access == LevelAccess.Build ? "can build now" : "can only look now";
        return Answer(new { arguments.Person, arguments.Access, arguments.Agents },
            person == null ? "Done."
            : arguments.Agents ? $"{person.Name}'s agents {(person.AccessOf(true) == arguments.Access ? what : $"can build as soon as {person.Name} can")}."
            : $"{person.Name} {what}.");
    }

    public sealed class Arguments
    {
        [Parameter("The number in front of the name in share-people.")]
        public required int Person
        {
            get;
            init;
        }

        [Parameter("What they may do.")]
        public required LevelAccess Access
        {
            get;
            init;
        }

        [Parameter("Change it for their agents and not for the person. Agents never may do more than the person.")]
        public bool Agents
        {
            get;
            init;
        }
    }
}

[Command("share-copies", "Decides whether the people in your shared level may save a copy of it. For the person who hosts only.", Access = CommandAccess.Dangerous)]
public sealed class ShareCopies(LevelWorkspace? workspace = null, IMultiplayer? multiplayer = null)
    : ShareCommand<ShareCopies.Arguments>(workspace, multiplayer)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Multiplayer.AllowCopies(arguments.Allowed);
        return Answer(new { arguments.Allowed }, arguments.Allowed ? "Guests may keep a copy." : "Guests may not keep a copy.");
    }

    public sealed class Arguments
    {
        [Parameter("true or false.")]
        public required bool Allowed
        {
            get;
            init;
        }
    }
}

[Command("share-remove", "Removes somebody from your shared level and changes the invitation. For the person who hosts only.", Access = CommandAccess.Dangerous)]
public sealed class ShareRemove(LevelWorkspace? workspace = null, IMultiplayer? multiplayer = null)
    : ShareCommand<ShareRemove.Arguments>(workspace, multiplayer)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var name = Multiplayer.Document?.Sharing?.Find(arguments.Person)?.Name;
        var invitation = Multiplayer.Remove(arguments.Person);
        return Answer(new { invitation }, $"{name} was removed. The invitation is now {invitation}");
    }

    public sealed class Arguments
    {
        [Parameter("The number in front of the name in share-people.")]
        public required int Person
        {
            get;
            init;
        }
    }
}
