//
// StartScreen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Showings;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;

namespace Fluint.Editor.Map.Start;

/// <summary>What the start screen offers, what is chosen in it, and when it goes. <see cref="StartPanel" /> draws it.</summary>
internal sealed class StartScreen(LevelWorkspace workspace, IStartDoor door, KeptOffers kept, MapKeys keys, SmallPictures pictures,
    InstancedView<IReadOnlyList<IShowingSource>> showings, Action<string> complain, ILocalizationManager? texts) : IDisposable
{
    /// <summary>The ids of what is always there.</summary>
    public const string New = "new", Choose = "open";

    /// <summary>More do not fit on the screen without scrolling, and are in the menu or the folder.</summary>
    private const int MostLast = 7;

    private string? _chosen;
    private string? _left;
    private string? _problem;
    private bool _wasOpen;

    /// <summary>The screen with the door that fits: projects are on a shelf, or they are folders.</summary>
    public static StartScreen For(ModulePacket packet, LevelWorkspace workspace, KeptOffers kept, SmallPictures pictures, MapFiles files, MapController map, ILocalizationManager? texts,
        IOutsideFiles? outside, IProjectShelf? shelf, RecentLevels? recent, ILevelDocuments documents, ILevelEditor editor, IFolderDialog? folders, Action choose)
    {
        // A view and not a copy: it follows when a module with a sample is added or replaced.
        var samples = packet.ViewInstances<IReadOnlyList<Sample>>(modules => [.. modules.OfType<ISampleSource>().SelectMany(source => source.Samples).OrderBy(sample => sample.Place)]);
        var showings = packet.ViewInstances<IReadOnlyList<IShowingSource>>(modules => [.. modules.OfType<IShowingSource>()]);
        IStartDoor door = shelf != null && outside != null ? new ShelfDoor(shelf, outside, workspace, samples, pictures, texts)
            : new FolderDoor(workspace, files, documents, editor, recent, samples, pictures, folders, choose, texts);
        return new StartScreen(workspace, door, kept, map.Keys, pictures, showings, problem => map.Say(problem, true), texts);
    }

    /// <summary>Whether it is on the screen. While an example is shown it is out of the way, and there again afterwards.</summary>
    public bool IsOpen => workspace.Start.IsOpen && workspace.Map.Stage == null;

    /// <summary>How large the window is.</summary>
    public Vector2 Room
    {
        get;
        private set;
    }

    /// <summary>The samples stand in rows of this many.</summary>
    public int Across => StartPanel.AcrossOf(Samples.Count, Room.X);

    public IStartDoor Door => door;

    /// <summary>What a crash has left behind.</summary>
    public KeptOffers Kept => kept;

    /// <summary>The samples that have a card.</summary>
    public IReadOnlyList<StartEntry> Samples => door.Samples.Any(entry => entry.IsHidden) ? [.. door.Samples.Where(entry => !entry.IsHidden)] : door.Samples;

    /// <summary>What somebody can build here step by step, see <see cref="Showing.Invites" />: the id and the line for it.</summary>
    public IReadOnlyList<(string Id, string Title)> Invitations
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StartEntry> Last => door.Last.Count > MostLast ? [.. door.Last.Take(MostLast)] : door.Last;

    /// <summary>What Enter does: the id of an entry, or one of the constants here.</summary>
    public string Chosen => _chosen is { } chosen && All.Contains(chosen) ? chosen : kept.Shown is [var left, ..] ? KeptOffers.IdOf(left)
        : (Last.FirstOrDefault(entry => entry.Problem == null) ?? door.Last.FirstOrDefault())?.Id ?? New;

    /// <summary>What went wrong with the last thing that was asked for, or what does not work at all, or null.</summary>
    public string? Problem => _problem ?? door.Problem;

    private IEnumerable<Showing> Builds => showings.Value.SelectMany(source => source.Showings).Where(showing => showing.Invites != null);

    private IEnumerable<string> All => [.. Left, .. Samples.Select(entry => entry.Id)];

    // Everything that is the person's, from above.
    private IEnumerable<string> Left => [.. kept.Shown.Select(KeptOffers.IdOf), New, Choose, .. Invitations.Select(one => one.Id), .. Last.Select(entry => entry.Id)];

    public string NameOf(string action)
    {
        return keys.NameOf(action);
    }

    public void Show()
    {
        workspace.Start.Show(workspace.Current);
    }

    public void Hide()
    {
        workspace.Start.Close();
    }

    /// <summary>Once per frame, before anything is drawn.</summary>
    /// <param name="isSeen">Whether nothing else is over the level.</param>
    /// <param name="room">How large the window is.</param>
    public void Follow(bool isSeen, Vector2 room)
    {
        Room = room;
        pictures.Begin();
        workspace.Start.Follow(workspace.Current);
        if (IsOpen && !_wasOpen)
        {
            (_chosen, _left, _problem) = (null, null, null);
            Invitations = [.. Builds.Select(showing => (showing.Id, showing.Invites!))];
        }

        if (IsOpen && kept.Notice != null)
        {
            kept.PutOff(); // Whoever has seen it here does not need a notice as well.
        }

        _wasOpen = IsOpen;
        if (workspace.Start.Wanted is { } wanted && Builds.All(showing => showing.Id != wanted))
        {
            workspace.Start.Wanted = null;
            Do(wanted);
            if (!IsOpen && _problem is { } problem)
            {
                complain(problem);
            }
        }

        try
        {
            door.Follow(isSeen && !IsOpen);
        }
        catch (LevelEditException exception) when (IsOpen)
        {
            _problem = Whole(exception);
        }
        catch (LevelEditException exception)
        {
            complain(Whole(exception));
        }
    }

    /// <summary>The keys of the screen, when nothing is open above it.</summary>
    public void Update(IInputManager input)
    {
        if (keys.IsPressed(input, MapKeys.StartNew) || keys.IsPressed(input, MapKeys.New))
        {
            Do(New);
        }
        else if (keys.IsPressed(input, MapKeys.StartOpen) || keys.IsPressed(input, MapKeys.Open))
        {
            Do(Choose);
        }
        else if (keys.IsPressed(input, MapKeys.Build))
        {
            Do(Chosen);
        }
        else if (keys.IsPressed(input, MapKeys.Cancel))
        {
            workspace.Start.Close();
        }
        else if (input.IsKeyJustPressed(Key.Up))
        {
            Move(0, -1);
        }
        else if (input.IsKeyJustPressed(Key.Down))
        {
            Move(0, 1);
        }
        else if (input.IsKeyJustPressed(Key.Left))
        {
            Move(-1, 0);
        }
        else if (input.IsKeyJustPressed(Key.Right))
        {
            Move(1, 0);
        }
    }

    /// <summary>Does what an id stands for. The person sees what goes wrong.</summary>
    public void Do(string id)
    {
        try
        {
            _problem = null;
            Run(id);
        }
        catch (LevelEditException exception)
        {
            _problem = Whole(exception);
        }
    }

    /// <summary>The same for somebody who wants to hear what goes wrong.</summary>
    /// <exception cref="LevelEditException">It cannot be done.</exception>
    public void Run(string id)
    {
        switch (id)
        {
            case New:
                door.New();
                break;
            case Choose:
                door.Choose();
                break;
            case var invited when Builds.Any(showing => showing.Id == invited):
                workspace.Start.Wanted = invited; // Whoever shows things takes it from there.
                break;
            case var left when kept.Find(left) is { } offer:
                kept.Open(offer);
                break;
            default:
                var entry = door.Last.Concat(door.Samples).FirstOrDefault(entry => entry.Id == id)
                            ?? throw new LevelEditException("unknown", texts.Text("start.unknown", "It is not on the start screen any more."));
                if (entry.Problem != null)
                {
                    throw new LevelEditException("not_now", entry.Problem);
                }

                door.Open(entry);
                break;
        }
    }

    public void Dispose()
    {
        pictures.Dispose();
    }

    private static string Whole(LevelEditException exception)
    {
        return $"{exception.Message} {exception.Hint}".TrimEnd();
    }

    // Two columns, what is the person's at the left and the samples at the right.
    internal void Move(int x, int y)
    {
        var across = Across;
        List<string> left = [.. Left];
        var samples = Samples.Select(entry => entry.Id).ToList();
        var now = Chosen;
        var row = left.IndexOf(now);
        var place = samples.IndexOf(now);
        if (row >= 0)
        {
            _left = now;
            _chosen = x > 0 ? samples.FirstOrDefault() ?? now : y != 0 ? left.ElementAtOrDefault(row + y) ?? now : now;
        }
        else if (place >= 0)
        {
            _chosen = x < 0 && place % across == 0 ? _left ?? left[0]
                : x > 0 && place % across == across - 1 ? now
                : samples.ElementAtOrDefault(place + x + y * across) ?? now;
        }
    }
}
