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
using Fluint.Layer.Threading;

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

    /// <summary>
    ///     What the last <see cref="Look" /> began, for a source that first has to go through very much. Until it has ended, what that returned is
    ///     not used, and <see cref="Look" /> is called again. Null when there is nothing to wait for.
    /// </summary>
    /// <remarks>So such work is done with <see cref="IBackground" />, and typing never stands still, also where there is only one thread.</remarks>
    IBackgroundWork? Preparing => null;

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
public sealed record FindRequest(FindWords Words, int Most, IReadOnlyList<string> Recent, CancellationToken Stop = default)
{
    /// <summary>The best of many things. What every source does that has a list of what there is.</summary>
    /// <param name="all">Everything there is.</param>
    /// <param name="id">The <see cref="Found.Id" /> of a thing. Asked for only when it matters.</param>
    /// <param name="name">What it is called, and what else is known about it.</param>
    /// <param name="make">The result for one of the best, with its score and the letters that fit.</param>
    /// <param name="otherWords">What else somebody might call it, or null. See <see cref="FindWords.In" />.</param>
    /// <returns>With nothing typed those chosen before, the last one first. Otherwise at most <see cref="Most" />, the best first.</returns>
    /// <exception cref="OperationCanceledException">Nobody waits any more.</exception>
    public IReadOnlyList<Found> Best<T>(IReadOnlyList<T> all, Func<T, string> id, Func<T, (string Name, string? More)> name, Func<T, FindMatch, Found> make,
        Func<T, string?>? otherWords = null)
    {
        ArgumentNullException.ThrowIfNull(all);
        var before = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < Recent.Count; i++)
        {
            before.TryAdd(Recent[i], i);
        }

        // The worst of those kept is the first to go. Of two that are equal the earlier one stays.
        var best = new PriorityQueue<(int At, double Score), (double, int)>();
        for (var i = 0; i < all.Count && (before.Count > 0 || !Words.IsEmpty); i++)
        {
            if (i % 1024 == 0)
            {
                Stop.ThrowIfCancellationRequested();
            }

            double score;
            if (Words.IsEmpty)
            {
                score = before.TryGetValue(id(all[i]), out var place) ? 1 + FindWords.LiftOf(place) : 0;
            }
            else
            {
                var (title, more) = name(all[i]);
                score = Words.ScoreOf(title, more, otherWords?.Invoke(all[i]));
                score += score > 0 && before.Count > 0 && before.TryGetValue(id(all[i]), out var place) ? FindWords.LiftOf(place) : 0;
            }

            if (score <= 0)
            {
                continue;
            }

            if (best.Count < Most)
            {
                best.Enqueue((i, score), (score, -i));
            }
            else
            {
                best.EnqueueDequeue((i, score), (score, -i));
            }
        }

        var found = new List<Found>(best.Count);
        while (best.TryDequeue(out var entry, out _))
        {
            var (title, more) = name(all[entry.At]);
            found.Add(make(all[entry.At], new FindMatch(entry.Score, Words.In(title, more, otherWords?.Invoke(all[entry.At]))?.Marked ?? [])));
        }

        found.Reverse();
        return found;
    }
}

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

    /// <summary>The keys that do the same, one press after the other and as a person reads them: <c>Cmd+D</c>, or <c>Q</c>, <c>J</c>, <c>M</c>.</summary>
    public IReadOnlyList<string> Keys
    {
        get;
        init;
    } = [];

    /// <summary>Whether it can be added to what is chosen already, see <see cref="FoundChoice.Adds" />.</summary>
    public bool CanAdd
    {
        get;
        init;
    }

    /// <summary>Whether it stands for all that fit, and not for one thing. Shift+Enter chooses it wherever it stands. It is about these words only, so nobody remembers it.</summary>
    public bool IsForAll
    {
        get;
        init;
    }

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

    /// <summary>For a question: the answer, in one or two short sentences. It is shown below the title when the result is the marked one.</summary>
    public string? Answer
    {
        get;
        init;
    }

    /// <summary>What can be done about it when there is more than one thing. Enter takes the first and Shift+Enter the second. Which one it was is in <see cref="FoundChoice.Way" />.</summary>
    public IReadOnlyList<FoundWay> Ways
    {
        get;
        init;
    } = [];

    /// <summary>What to ask before it is done, because it cannot be taken back, or null.</summary>
    public string? Warning
    {
        get;
        init;
    }
}

/// <summary>One of several things that can be done with a result.</summary>
/// <param name="Id">For <see cref="FoundChoice.Way" />.</param>
/// <param name="Title">What is written on its button.</param>
public sealed record FoundWay(string Id, string Title);

/// <param name="By">Who chose it. It may do no more than they may.</param>
/// <param name="Values">The values it needed, by <see cref="CommandParameter.Name" />, as text.</param>
public sealed record FoundChoice(CommandCaller By, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>What was typed when it was found.</summary>
    public string Words
    {
        get;
        init;
    } = "";

    /// <summary>Which of <see cref="Found.Ways" /> it was, or null when there are none.</summary>
    public string? Way
    {
        get;
        init;
    }

    /// <summary>Whether it comes to what is chosen already, or leaves it when it is among that. Only for what <see cref="Found.CanAdd" />.</summary>
    public bool Adds
    {
        get;
        init;
    }
}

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
