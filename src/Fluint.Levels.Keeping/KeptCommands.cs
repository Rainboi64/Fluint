//
// KeptCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;

namespace Fluint.Levels.Keeping;

/// <summary>What the commands about kept work share.</summary>
public abstract class KeptCommand<TArguments>(IKeptWork? kept) : Command<TArguments> where TArguments : class
{
    protected IKeptWork Kept => kept ?? throw new LevelEditException("not_loaded", "No loaded module keeps unsaved work.");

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

    /// <summary>One of them by its number, as the command <c>kept</c> counts.</summary>
    protected static KeptOffer Find(IReadOnlyList<KeptOffer> offers, int number)
    {
        return number >= 1 && number <= offers.Count ? offers[number - 1]
            : throw new LevelEditException("unknown", offers.Count == 0 ? "There is none." : $"There is no number {number}.", offers.Count == 0 ? null : "The command kept lists them.");
    }

    protected static string Describe(KeptOffer offer)
    {
        return FormattableString.Invariant($"{string.Join(", ", offer.Levels.Select(NameOf))}  {offer.Changed.ToLocalTime():yyyy-MM-dd HH:mm}  {offer.Folder}");
    }

    private static string NameOf(KeptLevel level)
    {
        return level.Path ?? (level.IsPrefab ? "a prefab that was never saved" : "a level that was never saved");
    }
}

[Command("kept", "Lists the unsaved work that Fluint keeps in case it ends unexpectedly: of the levels that are open now, what an earlier Fluint has left behind that way, and what was thrown away.",
    Access = CommandAccess.Read)]
public sealed class KeptList(IKeptWork? kept = null, LevelWorkspace? workspace = null) : KeptCommand<NoArguments>(kept)
{
    protected override string Do(NoArguments arguments)
    {
        List<string> lines = [];
        foreach (var level in (workspace?.Documents ?? []).Where(level => level.IsModified))
        {
            var at = Kept.KeptAt(level) is { } time ? FormattableString.Invariant($"kept at {time.ToLocalTime():HH:mm:ss}") : level.Sharing is { } sharing && sharing.Me != LevelSharing.HostNumber ? "not kept here, the host has it" : "not kept yet";
            lines.Add($"Open and not saved: {(level.Path == null ? "a new level" : Path.GetFileName(level.Path))}, {at}");
        }

        Add("Left behind by a Fluint that ended unexpectedly. kept-open <number> opens it:", Kept.Offers);
        Add("Thrown away, until Fluint is closed. kept-bring-back <number> undoes that:", Kept.ThrownAway);
        if (Kept.Problem is { } problem)
        {
            lines.Add(problem);
        }

        return lines.Count == 0 ? "There is no unsaved work." : string.Join('\n', lines);

        void Add(string title, IReadOnlyList<KeptOffer> offers)
        {
            if (offers.Count > 0)
            {
                lines.Add(title);
                lines.AddRange(offers.Select((offer, i) => $"  {i + 1}  {Describe(offer)}"));
            }
        }
    }
}

[Command("kept-open", "Opens unsaved work that an earlier Fluint has left behind, instead of what is open. The levels are as they were, with their own files, and still not saved. Refused while something open is not saved.",
    Access = CommandAccess.Write)]
public sealed class KeptOpen(IKeptWork? kept = null) : KeptCommand<KeptNumber>(kept)
{
    protected override string Do(KeptNumber arguments)
    {
        var offer = Find(Kept.Offers, arguments.Number);
        Kept.Open(offer);
        return $"Open, and not saved yet: {Describe(offer)}";
    }
}

// Dangerous, so no agent does it unless the person has allowed that: it is somebody's work.
[Command("kept-throw-away", "Throws away unsaved work that an earlier Fluint has left behind. It is deleted when Fluint is closed.", Access = CommandAccess.Dangerous)]
public sealed class KeptThrowAway(IKeptWork? kept = null) : KeptCommand<KeptNumber>(kept)
{
    protected override string Do(KeptNumber arguments)
    {
        var offer = Find(Kept.Offers, arguments.Number);
        Kept.ThrowAway(offer);
        return $"Thrown away: {Describe(offer)}\nkept-bring-back undoes that until Fluint is closed.";
    }
}

[Command("kept-bring-back", "Offers unsaved work again that was thrown away since Fluint was started.", Access = CommandAccess.Write)]
public sealed class KeptBringBack(IKeptWork? kept = null) : KeptCommand<KeptNumber>(kept)
{
    protected override string Do(KeptNumber arguments)
    {
        var offer = Find(Kept.ThrownAway, arguments.Number);
        Kept.BringBack(offer);
        return $"Offered again: {Describe(offer)}";
    }
}

/// <summary>Which of them.</summary>
public sealed class KeptNumber
{
    [Parameter("The number, as the command kept lists it.")]
    public int Number
    {
        get;
        init;
    } = 1;
}
