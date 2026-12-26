//
// MapFindSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Finding;

/// <summary>Something of the map editor that can be searched for. Without a map editor on the screen there is nothing.</summary>
public abstract class MapFindSource : IFindSource
{
    private static readonly Func<FindRequest, IReadOnlyList<Found>> Nothing = _ => [];

    private readonly InstancedView<IReadOnlyList<MapEditorScreen>> _screens;

    protected MapFindSource(ModulePacket packet, ILocalizationManager texts)
    {
        _screens = packet.ViewInstances<IReadOnlyList<MapEditorScreen>>(modules => [.. modules.OfType<MapEditorScreen>()]);
        Texts = texts;
    }

    internal ILocalizationManager Texts
    {
        get;
    }

    public abstract string Id
    {
        get;
    }

    public abstract string Title
    {
        get;
    }

    public abstract int Order
    {
        get;
    }

    public virtual IBackgroundWork? Preparing => null;

    private MapWindow? Window => _screens.Value.Select(screen => screen.Map).FirstOrDefault(window => window != null);

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        return Window is { } window ? Look(window) : Nothing;
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(choice);
        try
        {
            if (Window is not { } window)
            {
                return Refuse(Text("closed", "The map editor is not open."));
            }

            // What a tool is in the middle of is one step of its own, and nothing else can come in between.
            return window.Controller is { IsDragging: true, IsToolWaiting: false } ? Refuse(Text("find.busy", "Finish what you are drawing or moving first. Enter keeps it, and Esc puts it back."))
                : Choose(window, found, choice);
        }
        catch (Exception exception) when (exception is LevelEditException or PanelException or ThemeException)
        {
            return Refuse(exception.Message);
        }
    }

    internal abstract Func<FindRequest, IReadOnlyList<Found>> Look(MapWindow window);

    /// <summary>What to show for something that can be done, with the keys that do it now.</summary>
    internal static IReadOnlyList<Found> Best(FindRequest request, IReadOnlyList<Line> lines)
    {
        // What cannot be done now is still found, but nobody should have to pass it to get to something else.
        return request.Best(lines, line => line.Id, line => (line.Title, line.Place), (line, match) => new Found(line.Id, line.Title, line.Problem == null ? match.Score : match.Score / 2)
        {
            Marked = match.Marked, Icon = line.Icon, Note = line.Place, Keys = line.Keys.Length == 0 ? [] : line.Keys.Split('\n'), Problem = line.Problem
        }, line => line.OtherWords);
    }

    /// <summary>What is known of something to do, copied: another thread searches in it, and it must not hold on to a module.</summary>
    internal sealed record Line(string Id, string Title, string? Place, PanelIcon? Icon, string Keys, string? Problem, string? OtherWords)
    {
        // The keys in one text, so that two lines can be compared.
        public static Line Of(PanelAction action, string id, PanelIcon? icon, string? place)
        {
            return new Line(id, action.Title, place, icon, string.Join('\n', action.Way), action.Problem, action.OtherWords);
        }
    }

    internal abstract Task<FoundOutcome> Choose(MapWindow window, Found found, FoundChoice choice);

    protected static Task<FoundOutcome> Refuse(string reason)
    {
        return Task.FromResult(new FoundOutcome(reason, true));
    }

    protected string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return Texts.Text(name, english, values);
    }
}
