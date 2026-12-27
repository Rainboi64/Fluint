//
// KeptOffers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Localization;

namespace Fluint.Editor.Map.Start;

/// <summary>Unsaved work that a crash has left behind, for the person: on the start screen, or as a small notice when they went past that.</summary>
/// <param name="kept">Null when nothing is kept, as in a page.</param>
/// <param name="files">Asks about what is not saved.</param>
/// <param name="say">What happened, with a way back.</param>
/// <param name="texts">The language of the person.</param>
internal sealed class KeptOffers(IKeptWork? kept, MapFiles files, Action<string, Action> say, ILocalizationManager? texts)
{
    private const string Prefix = "kept.";

    // More than these push away what else is on the start screen. The next ones come when these are gone.
    private const int MostShown = 3;

    public IReadOnlyList<KeptOffer> Shown => kept == null ? [] : kept.Offers.Count > MostShown ? [.. kept.Offers.Take(MostShown)] : kept.Offers;

    public IReadOnlyList<KeptOffer> ThrownAway => kept?.ThrownAway ?? [];

    /// <summary>How many there are beside <see cref="Shown" />.</summary>
    public int More => (kept?.Offers.Count ?? 0) - Shown.Count;

    /// <summary>What the notice is about, or null when there is nothing to say.</summary>
    public KeptOffer? Notice => kept is { IsPutOff: false, Offers: [var first, ..] } ? first : null;

    /// <inheritdoc cref="IKeptWork.Problem" />
    public string? Problem => kept?.Problem;

    /// <summary>What it is called on the start screen.</summary>
    public static string IdOf(KeptOffer offer)
    {
        return Prefix + offer.Id;
    }

    public KeptOffer? Find(string id)
    {
        return id.StartsWith(Prefix, StringComparison.Ordinal) ? kept?.Offers.FirstOrDefault(offer => IdOf(offer) == id) : null;
    }

    /// <summary>The names of the levels: "colosseum", or "colosseum and 2 more".</summary>
    public string TitleOf(KeptOffer offer)
    {
        var name = NameOf(offer.Levels[0]);
        return offer.Levels.Count == 1 ? name : texts.Text("kept.several", "{0} and {1} more", name, offer.Levels.Count - 1);
    }

    /// <summary>All of them, and where they are.</summary>
    public string HintOf(KeptOffer offer)
    {
        return $"{string.Join(", ", offer.Levels.Select(NameOf))}\n{offer.Folder}";
    }

    /// <summary>The time, with the day when it was another one.</summary>
    public string TimeOf(KeptOffer offer)
    {
        var at = offer.Changed.ToLocalTime();
        var time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        return (DateTime.Today - at.Date).Days switch
        {
            <= 0 => time,
            1 => texts.Text("kept.yesterday", "yesterday {0}", time),
            _ => at.ToString("d MMM ", CultureInfo.InvariantCulture) + time
        };
    }

    /// <summary>Opens it. The person is asked first about what is open and not saved.</summary>
    /// <exception cref="LevelEditException">It cannot be opened. Somebody who is not at the screen also hears this when something is not saved.</exception>
    public void Open(KeptOffer offer)
    {
        if (CommandContext.Current is { Caller.IsAtScreen: false })
        {
            kept!.Open(offer);
        }
        else
        {
            files.LeaveAll(() => files.Try(() => kept!.Open(offer)));
        }
    }

    public void ThrowAway(KeptOffer offer)
    {
        kept!.ThrowAway(offer);
        say(texts.Text("kept.thrown", "{0} is thrown away.", TitleOf(offer)), () => BringBack(offer));
    }

    public void BringBack(KeptOffer offer)
    {
        kept!.BringBack(offer);
    }

    public void PutOff()
    {
        kept?.PutOff();
    }

    private string NameOf(KeptLevel level)
    {
        var name = level.Path == null ? texts.Text("kept.untitled", "untitled") : Path.GetFileNameWithoutExtension(level.Path);
        return level.IsPrefab ? texts.Text("files.prefab", "{0} (prefab)", name) : name;
    }
}
