//
// ObjectSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Finding;

/// <summary>The objects of the level. Choosing one selects it and shows it in the views.</summary>
public sealed class ObjectSource(ModulePacket packet, ILocalizationManager texts) : MapFindSource(packet, texts)
{
    private (MapScene Scene, int Version, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

    public override string Id => "map.objects";

    public override string Title => Text("find.objects", "Objects");

    public override int Order => 10;

    internal override Func<FindRequest, IReadOnlyList<Found>> Look(MapWindow window)
    {
        var scene = window.Controller.Scene;
        if (_seen is { } seen && seen.Scene == scene && seen.Version == scene.Version)
        {
            return seen.Look;
        }

        // Only what a result needs, and copied: the scene goes on changing while another thread searches.
        var objects = scene.Objects;
        var all = new Thing[objects.Count];
        for (var i = 0; i < all.Length; i++)
        {
            var item = objects[i];
            all[i] = new Thing(item.Id, item.Name, item.Class, item.Kind);
        }

        var look = Look(all, Text("find.unnamed", "Without a name"));
        _seen = (scene, scene.Version, look);
        return look;
    }

    internal override Task<FoundOutcome> Choose(MapWindow window, Found found, FoundChoice choice)
    {
        var map = window.Controller;
        if (!StableId.TryParse(found.Id, out var id) || map.Scene.Find(id) == null)
        {
            return Refuse(Text("find.object_gone", "{0} is not in this level any more.", found.Title));
        }

        map.Session.Selection = LevelSelection.Of(id);
        map.Actions.Frame();
        return FoundOutcome.Done;
    }

    private static Func<FindRequest, IReadOnlyList<Found>> Look(Thing[] all, string unnamed)
    {
        return request => request.Best(all, thing => thing.Id.ToString(), thing => (thing.Name.Length > 0 ? thing.Name : thing.Class ?? unnamed, thing.Class),
            (thing, match) => new Found(thing.Id.ToString(), thing.Name.Length > 0 ? thing.Name : thing.Class ?? unnamed, match.Score)
            {
                Marked = match.Marked, Icon = Icons.Of(thing.Kind, thing.Class), Note = thing.Class == thing.Name ? null : thing.Class
            });
    }

    private readonly record struct Thing(StableId Id, string Name, string? Class, LevelObjectKind Kind);
}
