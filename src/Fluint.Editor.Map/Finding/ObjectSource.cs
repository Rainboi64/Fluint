//
// ObjectSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Finding;

/// <summary>The objects of the level, and what is in its copies of prefabs. Choosing one selects it and shows it in the views.</summary>
public sealed class ObjectSource(ModulePacket packet, ILocalizationManager texts) : MapFindSource(packet, texts)
{
    private const string All = "all";

    // An object whose name was typed is what somebody means, also when a tool or a command is called like that too. A step more than any other score, and what was used before.
    private const double First = 120;

    // What is in copies counts as often as there are copies. Nobody looks through more than this.
    private const int MostInCopies = 50_000;

    private (MapScene Scene, int Version, Thing[] Things, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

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
        var all = Things(window.Controller);
        var words = new Words(Text("find.unnamed", "Without a name"), Text("find.hidden", "hidden"), Text("find.in", "in {0}", "\n"), Text("find.all", "Select all {0}", "\n"));
        IReadOnlyList<Found> Find(FindRequest request)
        {
            return Search(all, words, request);
        }

        _seen = (scene, scene.Version, all, Find);
        return Find;
    }

    internal override Task<FoundOutcome> Choose(MapWindow window, Found found, FoundChoice choice)
    {
        var map = window.Controller;
        var now = map.Session.Selection.Objects;
        List<StableId> chosen;
        if (found.Id == All)
        {
            _ = Look(window);
            var words = new FindWords(choice.Words);
            chosen = [.. _seen!.Value.Things.Where(thing => IsMeant(words, thing)).Select(thing => thing.Id).Distinct()];
        }
        else
        {
            chosen = StableId.TryParse(found.Id.Split('/')[0], out var id) && map.Scene.Find(id) != null ? [id] : [];
        }

        if (chosen.Count == 0)
        {
            return Refuse(Text("find.object_gone", "{0} is not in this level any more.", found.Title));
        }

        // It is about whole objects from here on. A tool would show its own marks and take the next click, and Edit mode is about one block.
        if (map.Edit.IsOn)
        {
            map.Edit.Leave();
        }

        map.State.Tool = SelectTool.ToolId;
        if (choice.Adds)
        {
            map.Session.Selection = LevelSelection.Of(now.Contains(chosen[0]) ? now.Where(id => id != chosen[0]) : now.Append(chosen[0]));
            return Task.FromResult(new FoundOutcome(Text("find.selected", "{0} selected", map.Session.Selection.Objects.Length)));
        }

        map.Session.Selection = LevelSelection.Of(chosen);
        map.Actions.Frame();
        return FoundOutcome.Done;
    }

    private static Thing[] Things(MapController map)
    {
        var all = new List<Thing>(map.Scene.Objects.Count);
        var inside = new Dictionary<LevelDocument, List<(string Name, string? Class)>>();
        var left = MostInCopies;
        foreach (var item in map.Scene.Objects)
        {
            all.Add(new Thing(item.Id, item.Name, item.Class, item.Kind, item.IsHidden, null));
            if (item.Kind != LevelObjectKind.Copy || left <= 0 || map.Document.ContentOf(item.Entity)?.Source is not { } source)
            {
                continue;
            }

            if (!inside.TryGetValue(source, out var names))
            {
                inside[source] = names = [.. source.Objects().Select(entity => (source.NameOf(entity), source.Registry.TryGet<EntityClass>(entity, out var role) ? role.ClassName : null)).Where(one => one.Item1.Length > 0)];
            }

            all.AddRange(names.Select(one => new Thing(item.Id, one.Name, one.Class, LevelObjectKind.Copy, item.IsHidden, item.Name)));
            left -= names.Count;
        }

        return [.. all];
    }

    // What "all of them" means: those that somebody would expect who reads the names, and not those that are only similar.
    private static bool IsMeant(FindWords words, Thing thing)
    {
        return FindWords.IsNamed(words.ScoreOf(thing.Name));
    }

    private static IReadOnlyList<Found> Search(Thing[] all, Words words, FindRequest request)
    {
        var found = request.Best(all, thing => thing.Key, thing => (NameOf(thing), thing.Class), (thing, match) => new Found(thing.Key, NameOf(thing), FindWords.IsNamed(match.Score) ? match.Score + First : match.Score)
        {
            Marked = match.Marked, Icon = Icons.Of(thing.Kind, thing.Class), CanAdd = true,
            Note = thing.Of != null ? words.In.Replace("\n", thing.Of) : thing.IsHidden ? words.Hidden : thing.Class == thing.Name ? null : thing.Class
        });
        if (request.Words.IsEmpty)
        {
            return found;
        }

        var ids = new HashSet<StableId>();
        for (var i = 0; i < all.Length; i++)
        {
            if (i % 1024 == 0)
            {
                request.Stop.ThrowIfCancellationRequested();
            }

            if (IsMeant(request.Words, all[i]))
            {
                ids.Add(all[i].Id);
            }
        }

        if (ids.Count < 2 || found.Count == 0)
        {
            return found;
        }

        // Right below the one that Enter takes, also when all the others fit just as well.
        var best = found[0].Score;
        var everything = new Found(All, words.All.Replace("\n", ids.Count.ToString(CultureInfo.CurrentCulture)), best + 1e-6)
        {
            IsForAll = true, Keys = ["Shift+Enter"], Icon = Icons.Of(LevelObjectKind.Group, null)
        };
        return [found[0] with { Score = best + 2e-6 }, everything, .. found.Skip(1)];

        string NameOf(Thing thing)
        {
            return thing.Name.Length > 0 ? thing.Name : thing.Class ?? words.Unnamed;
        }
    }

    private sealed record Words(string Unnamed, string Hidden, string In, string All);

    /// <param name="Of">For something in a copy of a prefab what the copy is called. <paramref name="Id" /> is that of the copy, which is what can be selected.</param>
    private readonly record struct Thing(StableId Id, string Name, string? Class, LevelObjectKind Kind, bool IsHidden, string? Of)
    {
        public string Key => Of == null ? Id.ToString() : $"{Id}/{Name}";
    }
}
