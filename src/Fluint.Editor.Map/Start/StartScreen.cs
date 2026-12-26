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
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Start;

/// <summary>What the start screen offers, what is chosen in it, and when it goes. <see cref="StartPanel" /> draws it.</summary>
internal sealed class StartScreen(LevelWorkspace workspace, IStartDoor door, MapKeys keys, InstancedView<IReadOnlyList<IFirstBuild>> builds, SmallPictures pictures,
    ILocalizationManager? texts) : IDisposable
{
    /// <summary>The ids of what is always there.</summary>
    public const string New = "new", Choose = "open", Build = "build";

    /// <summary>More do not fit on the screen without scrolling, and are in the menu or the folder.</summary>
    private const int MostLast = 7;

    private string? _chosen;
    private string? _left;
    private string? _problem;
    private bool _wasOpen;

    /// <summary>The screen with the door that fits: projects are on a shelf, or they are folders.</summary>
    public static StartScreen For(ModulePacket packet, LevelWorkspace workspace, SmallPictures pictures, MapFiles files, MapController map, ILocalizationManager? texts,
        IOutsideFiles? outside, IProjectShelf? shelf, RecentLevels? recent, ILevelDocuments documents, ILevelEditor editor, ILevelRunner? runner, Action choose)
    {
        // A view and not a copy: it follows when a module with a sample is added or replaced.
        var samples = packet.ViewInstances<IReadOnlyList<Sample>>(modules => [.. modules.OfType<ISampleSource>().SelectMany(source => source.Samples).OrderBy(sample => sample.Place)]);
        var builds = packet.ViewInstances<IReadOnlyList<IFirstBuild>>(modules => [.. modules.OfType<IFirstBuild>()]);
        IStartDoor door = shelf != null && outside != null ? new ShelfDoor(shelf, outside, workspace, samples, pictures, texts)
            : new FolderDoor(workspace, files, documents, editor, recent, samples, pictures, runner, choose, texts);
        return new StartScreen(workspace, door, map.Keys, builds, pictures, texts);
    }

    public bool IsOpen => workspace.Start.IsOpen;

    /// <summary>How large the window is.</summary>
    public Vector2 Room
    {
        get;
        private set;
    }

    /// <summary>The samples stand in rows of this many.</summary>
    public int Across => StartPanel.AcrossOf(door.Samples.Count, Room.X);

    public IStartDoor Door => door;

    public IReadOnlyList<StartEntry> Last => door.Last.Count > MostLast ? [.. door.Last.Take(MostLast)] : door.Last;

    public IFirstBuild? FirstBuild => builds.Value is [var first, ..] ? first : null;

    /// <summary>What Enter does: the id of an entry, or one of the constants here.</summary>
    public string Chosen => _chosen is { } chosen && All.Contains(chosen) ? chosen : (Last.FirstOrDefault(entry => entry.Problem == null) ?? door.Last.FirstOrDefault())?.Id ?? New;

    /// <summary>What went wrong with the last thing that was asked for, or what does not work at all, or null.</summary>
    public string? Problem => _problem ?? door.Problem;

    private IEnumerable<string> All => [New, Choose, .. Last.Select(entry => entry.Id), .. door.Samples.Select(entry => entry.Id), .. FirstBuild != null ? (string[])[Build] : []];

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
        door.Follow(isSeen && !IsOpen);
        workspace.Start.Follow(workspace.Current);
        if (IsOpen && !_wasOpen)
        {
            (_chosen, _left, _problem) = (null, null, null);
        }

        _wasOpen = IsOpen;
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
            _problem = $"{exception.Message} {exception.Hint}".TrimEnd();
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
            case Build when FirstBuild is { } build:
                door.New();
                workspace.Start.Close();
                build.Begin();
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

    // Two columns, what is the person's at the left and the samples at the right, and the one line below both.
    private void Move(int x, int y)
    {
        var across = Across;
        List<string> left = [New, Choose, .. Last.Select(entry => entry.Id)];
        var samples = door.Samples.Select(entry => entry.Id).ToList();
        var now = Chosen;
        var row = left.IndexOf(now);
        var place = samples.IndexOf(now);
        if (row >= 0)
        {
            _left = now;
            _chosen = x > 0 ? samples.FirstOrDefault() ?? now : y != 0 ? left.ElementAtOrDefault(row + y) ?? (y > 0 && FirstBuild != null ? Build : now) : now;
        }
        else if (place >= 0)
        {
            _chosen = x < 0 && place % across == 0 ? _left ?? left[0]
                : x > 0 && place % across == across - 1 ? now
                : samples.ElementAtOrDefault(place + x + y * across) ?? (y > 0 && FirstBuild != null ? Build : now);
        }
        else
        {
            _chosen = y < 0 ? _left ?? left[^1] : now;
        }
    }
}
