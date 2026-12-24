//
// IFinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Threading.Tasks;

namespace Fluint.Layer.Finding;

/// <summary>Searches all <see cref="IFindSource" /> at once, on other threads. For the main thread only.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IFinder : IModule
{
    /// <summary>What was found so far for these words. Ask again on the next frame: results come in as each source is done.</summary>
    /// <remarks>
    ///     It never waits. Until there is something new, the results are those of the words before, so that nothing flickers;
    ///     <see cref="FindResults.IsFor" /> says which they are.
    /// </remarks>
    /// <param name="words">What the person typed. Empty for what was used last.</param>
    FindResults Find(string words);

    /// <summary>Waits a moment for <see cref="Find" /> to be done, for someone who asks only once.</summary>
    FindResults FindNow(string words);

    /// <summary>Does what choosing the result means, and remembers it as used last in this project.</summary>
    Task<FoundOutcome> Choose(FoundIn result, FoundChoice choice);

    /// <summary>Forgets the results, and with them everything that belongs to a module.</summary>
    void Rest();
}

/// <param name="IsFor">The words these results are for.</param>
/// <param name="Groups">The results, the best group first.</param>
/// <param name="IsDone">Whether all sources have answered.</param>
/// <param name="Problems">Sources that failed or take too long, in words for the person.</param>
public sealed record FindResults(string IsFor, IReadOnlyList<FoundGroup> Groups, bool IsDone, IReadOnlyList<string> Problems);

/// <param name="Title">What is above them.</param>
/// <param name="Items">The best first.</param>
public sealed record FoundGroup(string Title, IReadOnlyList<FoundIn> Items);

/// <param name="Source">The <see cref="IFindSource.Id" />.</param>
/// <param name="Item">The result.</param>
public sealed record FoundIn(string Source, Found Item);
