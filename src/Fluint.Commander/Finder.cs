//
// Finder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Modularity;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;

namespace Fluint.Commander;

/// <inheritdoc cref="IFinder" />
/// <remarks>
///     One search per source at a time. When the person types on meanwhile, the newest words are searched for next, and those in
///     between never: so nothing piles up, however fast somebody types.
/// </remarks>
public sealed class Finder : IFinder, IModuleUser, IDisposable
{
    private const int MostOfAGroup = 5, MostOfAll = 14, MostRecent = 8, MostOfASource = 12;

    // How often the sources are asked for something new while the words stay the same.
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(500);

    // Results of the words before are shown so long, which is enough for no flicker and too short to choose the wrong one.
    private static readonly TimeSpan Keep = TimeSpan.FromMilliseconds(120);

    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(2);

    private readonly IBackground _background;
    private readonly List<Task> _choosing = [];
    private readonly ILogger? _logger;
    private readonly Recents _recents;
    private readonly Dictionary<IFindSource, Search> _searches = new(ReferenceEqualityComparer.Instance);
    private readonly InstancedView<IReadOnlyList<IFindSource>> _sources;
    private readonly ILocalizationManager? _texts;
    private readonly LevelWorkspace _workspace;
    private int _holds;
    private FindResults _last = new("", [], false, []);
    private long _lookedAt;
    private CancellationTokenSource _stop = new();
    private long _typedAt;
    private string? _words;

    public Finder(ModulePacket packet, LevelWorkspace workspace, IBackground background, ILogger? logger = null, ILocalizationManager? texts = null, IApplicationStorage? storage = null)
    {
        (_workspace, _background, _logger, _texts) = (workspace, background, logger, texts);
        _recents = new Recents(storage, logger);
        _sources = packet.ViewInstances<IReadOnlyList<IFindSource>>(modules => [.. modules.OfType<IFindSource>()]);
    }

    private IEnumerable<Looking> Running => _searches.Values.Select(search => search.Running).OfType<Looking>();

    private IReadOnlyList<Recents.Entry> Recent => _recents.Of(_workspace.ProjectFolder);

    public FindResults Find(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (_holds > 0)
        {
            return new FindResults(words, [], false, []);
        }

        words = words.Trim();
        var now = Stopwatch.GetTimestamp();
        var isNew = _words != words;
        if (isNew)
        {
            (_words, _typedAt) = (words, now);
        }

        var looks = isNew || Stopwatch.GetElapsedTime(_lookedAt, now) > LookEvery;
        _lookedAt = looks ? now : _lookedAt;
        var sources = _sources.Value;
        var hasChanged = isNew;
        foreach (var gone in _searches.Keys.Except(sources, ReferenceEqualityComparer.Instance).Cast<IFindSource>().ToList())
        {
            hasChanged |= _searches.Remove(gone);
        }

        foreach (var source in sources)
        {
            if (!_searches.TryGetValue(source, out var search))
            {
                _searches[source] = search = new Search(IdOf(source));
                hasChanged = true;
            }

            hasChanged |= Follow(source, search, looks, now);
        }

        // What is still from the words before goes away when it takes longer, and that is a change too.
        var isStale = Stopwatch.GetElapsedTime(_typedAt, now) > Keep;
        if (hasChanged || !_last.IsDone)
        {
            _last = Together(words, sources, isStale);
        }

        return _last;
    }

    public FindResults FindNow(string words)
    {
        // What changed since the last look counts too, because whoever calls this does not come back in the next frame.
        _lookedAt = 0;
        var results = Find(words);
        for (var i = 0; i < 20 && _holds == 0; i++)
        {
            if (_sources.Value.Select(PreparingOf).FirstOrDefault(work => work != null) is { } preparing)
            {
                // Then the source is asked once more.
                HasEnded(preparing, TimeSpan.FromMilliseconds(50));
                _lookedAt = 0;
            }
            else if (Running.FirstOrDefault() is { } running)
            {
                running.Work.Wait(TimeSpan.FromMilliseconds(50));
            }
            else if (!results.IsDone)
            {
                _lookedAt = 0;
            }
            else
            {
                break;
            }

            results = Find(words);
        }

        return results;
    }

    public Task<FoundOutcome> Choose(FoundIn result, FoundChoice choice)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(choice);
        if (_holds > 0 || _sources.Value.FirstOrDefault(known => IdOf(known) == result.Source) is not { } source)
        {
            return Task.FromResult(new FoundOutcome(_texts.Text("gone", "{0} is not there any more.", result.Item.Title), true));
        }

        // What an agent does here is not what the person did last.
        if (choice.By.Kind == CommandCallerKind.Console && !result.Item.IsForAll)
        {
            _recents.Add(_workspace.ProjectFolder, result.Source, result.Item.Id);
            _words = null;
        }

        _choosing.RemoveAll(task => task.IsCompleted);
        Task<FoundOutcome> doing;
        try
        {
            doing = source.Choose(result.Item, choice);
        }
        catch (Exception exception)
        {
            return Task.FromResult(Failed(result.Item, exception));
        }

        if (doing.IsCompletedSuccessfully)
        {
            return doing;
        }

        var watched = Watch(doing, result.Item);
        _choosing.Add(watched);
        return watched;
    }

    public void Rest()
    {
        // A search that is running goes on to its end and keeps what it needs until then. Nobody asks for it any more.
        foreach (var search in _searches.Values)
        {
            search.Forget();
        }

        (_words, _last) = (null, new FindResults("", [], false, []));
    }

    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        _holds++;
        _stop.Cancel();
        var hold = new Hold(this);
        try
        {
            if (!_sources.Value.All(source => PreparingOf(source) is not { } work || HasEnded(work, patience)) || !HaveEnded(patience) || !Task.WaitAll([.. _choosing], patience))
            {
                hold.Dispose();
                throw new ModuleException("Something that was chosen or searched for in the Commander is still running and does not stop.");
            }
        }
        catch (AggregateException)
        {
            // It ended, which is all that matters here.
        }

        _searches.Clear();
        _choosing.Clear();
        (_words, _last) = (null, new FindResults("", [], false, []));
        return hold;
    }

    public void Dispose()
    {
        _holds++;
        _stop.Cancel();

        // This runs code of this module, which can only be unloaded once it has ended.
        HaveEnded(TimeSpan.FromSeconds(2));
        _searches.Clear();
    }

    /// <summary>Waits for all searches together.</summary>
    private bool HaveEnded(TimeSpan patience)
    {
        var began = Stopwatch.GetTimestamp();
        return Running.All(running =>
        {
            var left = patience - Stopwatch.GetElapsedTime(began);
            return running.Work.Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero);
        });
    }

    // Takes what is done, and begins what is needed. True when there is something new to show.
    private bool Follow(IFindSource source, Search search, bool looks, long now)
    {
        var hasChanged = false;
        if (search.Running is { Work.HasEnded: true } done)
        {
            hasChanged = true;
            search.Running = null;
            if (done.Found != null)
            {
                (search.Found, search.Of, search.With, search.Problem) = (done.Found, search.RunningFor, search.RunningWith, null);
            }
            else if (done.Exception is { } exception)
            {
                Fail(search, search.RunningFor, search.RunningWith, exception);
            }

            search.RunningWith = null;
        }

        if (search.Running != null)
        {
            var isSlow = Stopwatch.GetElapsedTime(search.Since, now) > Slow;
            hasChanged |= isSlow != search.IsSlow;
            search.IsSlow = isSlow;
            return hasChanged;
        }

        search.IsSlow = false;
        if (!looks && search.Of == _words)
        {
            return hasChanged;
        }

        Func<FindRequest, IReadOnlyList<Found>> look;
        try
        {
            look = source.Look();
            if (source.Preparing is { HasEnded: false })
            {
                return hasChanged;
            }
        }
        catch (Exception exception)
        {
            Fail(search, _words!, null, exception);
            return true;
        }

        if (search.Of == _words && (ReferenceEquals(look, search.With) || (search.Problem != null && search.With != null)))
        {
            return hasChanged;
        }

        var request = new FindRequest(new FindWords(_words!), _words!.Length == 0 ? MostRecent : MostOfASource,
            [.. Recent.Where(entry => entry.Source == search.Id).Select(entry => entry.Id)], _stop.Token);
        (search.RunningFor, search.RunningWith, search.Since) = (_words!, look, now);
        search.Running = new Looking(_background, look, request);
        return hasChanged;
    }

    private void Fail(Search search, string words, Func<FindRequest, IReadOnlyList<Found>>? look, Exception exception)
    {
        // Once per kind of problem, not for every letter.
        if (search.Problem == null)
        {
            _logger?.Warning("[{0}] {1}", "Commander", $"The source {search.Id} failed: {exception}");
        }

        // Only text is kept: an exception knows the methods it came through, and would hold a replaced module in memory.
        (search.Found, search.Of, search.With, search.Problem) = ([], words, look, _texts.Text("source.failed", "{0} cannot be searched now: {1}", search.Id, exception.Message));
    }

    private FindResults Together(string words, IReadOnlyList<IFindSource> sources, bool isStale)
    {
        var isDone = true;
        var problems = new List<string>();
        var groups = new List<(string Title, int Order, List<FoundIn> Items)>();
        foreach (var source in sources)
        {
            var search = _searches[source];
            var isCurrent = search.Of == words;
            isDone &= isCurrent;
            if (search.Problem != null)
            {
                problems.Add(search.Problem);
            }
            else if (search.IsSlow)
            {
                problems.Add(_texts.Text("source.slow", "{0} is still searching.", TitleOf(source)));
            }

            foreach (var item in isCurrent || !isStale ? search.Found : [])
            {
                var title = item.Group ?? TitleOf(source);
                var at = groups.FindIndex(group => group.Title == title);
                if (at < 0)
                {
                    at = groups.Count;
                    groups.Add((title, OrderOf(source), []));
                }

                groups[at].Items.Add(new FoundIn(search.Id, item));
            }
        }

        if (words.Length == 0)
        {
            var recent = Recent.Select((entry, place) => (entry, place)).ToDictionary(pair => (pair.entry.Source, pair.entry.Id), pair => pair.place);
            var used = groups.SelectMany(group => group.Items).Where(item => recent.ContainsKey((item.Source, item.Item.Id)))
                .OrderBy(item => recent[(item.Source, item.Item.Id)]).Take(MostRecent).ToList();
            return new FindResults(words, used.Count == 0 ? [] : [new FoundGroup(_texts.Text("recent", "Used last"), used)], isDone, problems);
        }

        var left = MostOfAll;
        var shown = new List<FoundGroup>();
        foreach (var (title, _, items) in groups.OrderByDescending(group => group.Items.Max(item => item.Item.Score)).ThenBy(group => group.Order))
        {
            var best = items.OrderByDescending(item => item.Item.Score).Take(Math.Min(MostOfAGroup, left)).ToList();
            left -= best.Count;
            if (best.Count > 0)
            {
                shown.Add(new FoundGroup(title, best));
            }
        }

        return new FindResults(words, shown, isDone, problems);
    }

    private async Task<FoundOutcome> Watch(Task<FoundOutcome> doing, Found item)
    {
        try
        {
            return await doing.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return Failed(item, exception);
        }
    }

    private FoundOutcome Failed(Found item, Exception exception)
    {
        _logger?.Warning("[{0}] {1}", "Commander", $"Choosing {item.Id} failed: {exception}");
        return new FoundOutcome($"{item.Title}: {exception.Message}", true);
    }

    // The code of a module, where anything can go wrong.
    private static string IdOf(IFindSource source)
    {
        try
        {
            return source.Id;
        }
        catch (Exception)
        {
            return source.GetType().FullName!;
        }
    }

    private static IBackgroundWork? PreparingOf(IFindSource source)
    {
        try
        {
            return source.Preparing is { HasEnded: false } work ? work : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // With a problem it has ended too. The source says so when it is asked the next time.
    private static bool HasEnded(IBackgroundWork work, TimeSpan patience)
    {
        try
        {
            return work.Wait(patience);
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static string TitleOf(IFindSource source)
    {
        try
        {
            return source.Title;
        }
        catch (Exception)
        {
            return IdOf(source);
        }
    }

    private static int OrderOf(IFindSource source)
    {
        try
        {
            return source.Order;
        }
        catch (Exception)
        {
            return int.MaxValue;
        }
    }

    private sealed class Search(string id)
    {
        public string Id => id;

        /// <summary>The results, the words they are for, and what was searched.</summary>
        public IReadOnlyList<Found> Found = [];

        public string? Of;
        public Func<FindRequest, IReadOnlyList<Found>>? With;
        public string? Problem;

        public Looking? Running;
        public string RunningFor = "";
        public Func<FindRequest, IReadOnlyList<Found>>? RunningWith;
        public long Since;
        public bool IsSlow;

        public void Forget()
        {
            (Found, Of, With) = ([], null, null);
        }
    }

    /// <summary>One search beside the picture.</summary>
    private sealed class Looking
    {
        public Looking(IBackground background, Func<FindRequest, IReadOnlyList<Found>> look, FindRequest request)
        {
            Work = background.Start("Search", () =>
            {
                try
                {
                    request.Stop.ThrowIfCancellationRequested();
                    Found = look(request);
                }
                catch (OperationCanceledException) when (request.Stop.IsCancellationRequested)
                {
                    // Nobody wants it any more.
                }
                catch (Exception exception)
                {
                    Exception = exception;
                }

                return false;
            });
        }

        public IBackgroundWork Work { get; }

        /// <summary>What was found. Read it when <see cref="Work" /> has ended.</summary>
        public IReadOnlyList<Found>? Found { get; private set; }

        public Exception? Exception { get; private set; }
    }

    private sealed class Hold(Finder finder) : IDisposable
    {
        private Finder? _finder = finder;

        public void Dispose()
        {
            if (_finder is { } held)
            {
                held._stop = new CancellationTokenSource();
                held._holds--;
                _finder = null;
            }
        }
    }
}
