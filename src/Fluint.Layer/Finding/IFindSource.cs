//
// IFindSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Commands;

namespace Fluint.Layer.Finding;

/// <summary>One kind of thing that a person can search for and choose, such as the objects of the level or the commands.</summary>
/// <remarks>
///     Every class that implements this is found by the module scan, and comes and goes with its module. One that fails is left out
///     and named, and does not hold up the others. See <c>docs/articles/commander.md</c>.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IFindSource : IModule
{
    /// <summary>Unique and never translated, with the part of the program in front: <c>map.objects</c>.</summary>
    string Id
    {
        get;
    }

    /// <summary>What all of it is called, above the results. Goes through <see cref="Localization.ILocalizationManager" />.</summary>
    string Title
    {
        get;
    }

    /// <summary>Between two sources whose best results fit equally well, the lower one is first.</summary>
    int Order => 100;

    /// <summary>What there is now, as something that can be searched on another thread.</summary>
    /// <remarks>
    ///     Called on the main thread, whenever another text is searched for and twice a second after that. So this only takes hold of
    ///     what there is, and leaves the work to the function it returns. That one runs on another thread, and must not touch the level,
    ///     a panel or anything else that belongs to the main thread.
    /// </remarks>
    /// <returns>The same function as before while there is nothing new, so that nobody searches again for nothing.</returns>
    Func<FindRequest, IReadOnlyList<Found>> Look();

    /// <summary>Does what choosing means here: shows the object, runs the command, opens the file.</summary>
    /// <remarks>Called on the main thread. What takes long goes on in the task.</remarks>
    /// <param name="found">Something this source found. It may be gone by now, which is an answer like any other problem.</param>
    /// <param name="choice">Who chose it, and the values it needed.</param>
    Task<FoundOutcome> Choose(Found found, FoundChoice choice);
}

/// <summary>What is searched for.</summary>
/// <param name="Words">What was typed. When it is empty, only what is in <paramref name="Recent" /> is wanted.</param>
/// <param name="Most">How many results are wanted at the most, the best of them.</param>
/// <param name="Recent">What was chosen from this source before, by <see cref="Found.Id" />, the last one first.</param>
/// <param name="Stop">Nobody waits for the answer any more.</param>
public sealed record FindRequest(FindWords Words, int Most, IReadOnlyList<string> Recent, CancellationToken Stop = default);

/// <summary>One result.</summary>
/// <param name="Id">Unique in its source, and the same tomorrow, so that it can be remembered.</param>
/// <param name="Title">What it is called.</param>
/// <param name="Score">How well it fits, from <see cref="FindMatch.Score" />.</param>
public sealed record Found(string Id, string Title, double Score = 0)
{
    /// <summary>What tells it apart from others of the same name: a folder, what it does.</summary>
    public string? Note
    {
        get;
        init;
    }

    /// <summary>The letters of the title that fit, see <see cref="FindMatch.Marked" />.</summary>
    public IReadOnlyList<int> Marked
    {
        get;
        init;
    } = [];

    public UI.Panels.PanelIcon? Icon
    {
        get;
        init;
    }

    /// <summary>The keys that do the same, as a person reads them.</summary>
    public string Keys
    {
        get;
        init;
    } = "";

    /// <summary>Above which results it stands, when that is not the <see cref="IFindSource.Title" />.</summary>
    public string? Group
    {
        get;
        init;
    }

    /// <summary>Why it cannot be chosen now, or null. It is shown all the same, so that nobody looks for it in vain.</summary>
    public string? Problem
    {
        get;
        init;
    }

    /// <summary>Whether agents can only see it, see <see cref="UI.Panels.IPanelUi.PersonOnly" />.</summary>
    public bool IsPersonOnly
    {
        get;
        init;
    }

    /// <summary>What choosing it needs to know. Whoever chooses is asked for those that are required and not in <see cref="Given" />.</summary>
    public IReadOnlyList<CommandParameter> Values
    {
        get;
        init;
    } = [];

    /// <summary>The values that were in the text already, by <see cref="CommandParameter.Name" />.</summary>
    public IReadOnlyDictionary<string, string> Given
    {
        get;
        init;
    } = new Dictionary<string, string>();

    /// <summary>What to ask before it is done, because it cannot be taken back, or null.</summary>
    public string? Warning
    {
        get;
        init;
    }
}

/// <param name="By">Who chose it. It may do no more than they may.</param>
/// <param name="Values">The values it needed, by <see cref="CommandParameter.Name" />, as text.</param>
public sealed record FoundChoice(CommandCaller By, IReadOnlyDictionary<string, string> Values);

/// <summary>What came of choosing something.</summary>
/// <param name="Text">What to tell the person, or empty when they see it anyway.</param>
/// <param name="IsProblem">Whether it did not work.</param>
public sealed record FoundOutcome(string Text = "", bool IsProblem = false)
{
    /// <summary>Nothing to say.</summary>
    public static Task<FoundOutcome> Done
    {
        get;
    } = Task.FromResult(new FoundOutcome());
}
