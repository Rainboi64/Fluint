//
// HowSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Showings;
using Fluint.Layer.UI.Panels;

namespace Fluint.Showings;

/// <summary>Finds the answers to questions about using Fluint, however they are asked.</summary>
public sealed class HowSource(IShowings showings, ILocalizationManager? texts = null) : IFindSource
{
    private const string Show = "show", Begin = "begin";

    // A question is answered before anything is found that only has one of its words in its name.
    private const double Question = 25;

    // So many of the words have to be known. The others may be what somebody calls their things.
    private const double Enough = 0.6;

    private static readonly PanelIcon Icon = new("question",
        [[new(0.3f, 0.35f), new(0.32f, 0.22f), new(0.5f, 0.15f), new(0.68f, 0.22f), new(0.7f, 0.36f), new(0.62f, 0.48f), new(0.5f, 0.56f), new(0.5f, 0.68f)], [new(0.5f, 0.82f), new(0.5f, 0.87f)]]);

    private (IReadOnlyList<Line> Lines, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

    // Copied, because another thread searches in it.
    private sealed record Line(string Id, string Title, string Answer, string? OtherWords, bool CanShow, bool CanBegin, bool IsBuild);

    public string Id => "showings";

    public string Title => texts.Text("how", "How to");

    public int Order => 12;

    // Words that a question has whatever it is about.
    private HashSet<string> Empty => [.. texts.Text("empty_words",
        "how do does did i can could you we to the a an my this that these those it its is are in into on onto of for with at from and or some something one what where which way want need would like please me show make get let use using fluint")
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        var canShow = showings.WhyNot() == null;
        List<Line> lines = [.. showings.All.Select(showing => new Line(showing.Id, showing.Title, showing.Answer, showing.OtherWords, canShow, showings.CanBegin(showing), showing.IsBuild))];
        if (_seen is { } seen && seen.Lines.SequenceEqual(lines))
        {
            return seen.Look;
        }

        var (empty, asks) = (Empty, texts.Text("asking_words", "how what where can show").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        string[] ways = [texts.Text("show", "Show me"), texts.Text("begin", "Just do it"), texts.Text("build", "Build it")];
        IReadOnlyList<Found> Find(FindRequest request)
        {
            return request.Words.IsEmpty ? [] : [.. lines.Select(line => Of(line, request.Words.Text)).OfType<Found>().OrderByDescending(found => found.Score).Take(request.Most)];
        }

        Found? Of(Line line, string text)
        {
            var score = ScoreOf(line, text, empty, asks);
            return score <= 0 ? null : new Found(line.Id, line.Title, score)
            {
                Answer = line.Answer, Icon = Icon, IsPersonOnly = true,
                Ways = [.. new[] { line.CanShow ? new FoundWay(Show, ways[line.IsBuild ? 2 : 0]) : null, line.CanBegin ? new FoundWay(Begin, ways[1]) : null }.OfType<FoundWay>()]
            };
        }

        _seen = (lines, Find);
        return Find;
    }

    private static double ScoreOf(Line line, string text, HashSet<string> empty, string[] asks)
    {
        var words = text.ToLowerInvariant().Split([' ', '\t', '?', '!', '.', ',', '-', '"', '\''], StringSplitOptions.RemoveEmptyEntries);
        var isQuestion = text.TrimEnd().EndsWith('?') || (words.Length > 1 && asks.Contains(words[0]));
        List<string> about = [.. words.Where(word => !empty.Contains(word))];
        if (about.Count == 0)
        {
            return 0;
        }

        var scores = about.Select(word => Math.Max(new FindWords(word).ScoreOf(line.Title, null, line.OtherWords), new FindWords(Single(word)).ScoreOf(line.Title, null, line.OtherWords))).ToList();
        // Without a question it stands beside everything else that has the name, so all has to fit.
        return scores.Count(score => score > 0) < about.Count * (isQuestion ? Enough : 1) ? 0 : scores.Average() + (isQuestion ? Question : 0);
    }

    // "holes" is about a hole.
    private static string Single(string word)
    {
        return word.Length > 3 && word.EndsWith('s') ? word[..^1] : word;
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(choice);
        if (choice.By.Kind == CommandCallerKind.Agent)
        {
            return Task.FromResult(new FoundOutcome("This takes the mouse of the person. Offer it to them with the command show.", true));
        }

        if (showings.All.FirstOrDefault(showing => showing.Id == found.Id) is not { } showing)
        {
            return Task.FromResult(new FoundOutcome(texts.Text("gone", "{0} is not there any more.", found.Title), true));
        }

        try
        {
            switch (choice.Way)
            {
                case Show:
                    showings.Play(showing);
                    break;
                case Begin:
                    showings.Begin(showing);
                    break;
                default:
                    return Task.FromResult(new FoundOutcome(showing.Answer));
            }
        }
        catch (LevelEditException exception)
        {
            return Task.FromResult(new FoundOutcome(exception.Message, true));
        }

        return FoundOutcome.Done;
    }
}
