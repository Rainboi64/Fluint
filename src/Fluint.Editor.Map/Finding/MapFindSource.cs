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
            return window.Controller.IsDragging ? Refuse(Text("find.busy", "Finish what you are drawing or moving first. Enter keeps it, and Esc puts it back."))
                : Choose(window, found, choice);
        }
        catch (Exception exception) when (exception is LevelEditException or PanelException or ThemeException)
        {
            return Refuse(exception.Message);
        }
    }

    internal abstract Func<FindRequest, IReadOnlyList<Found>> Look(MapWindow window);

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
