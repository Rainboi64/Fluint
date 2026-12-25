//
// Drafts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Editor.Map.Others;

internal enum GhostLook
{
    /// <summary>What would be new, or how something would be then.</summary>
    Coming,

    /// <summary>Where something is that would be elsewhere or have another shape, or that would be gone.</summary>
    Leaving
}

/// <summary>Something that is not in the level yet, in the colour of whoever is writing it.</summary>
internal readonly record struct Ghost(SceneObject Item, uint Color, GhostLook Look);

/// <summary>What others are still writing: finds the objects of every <see cref="LevelPreview" /> in the level that is open.</summary>
/// <remarks>Only the objects that a preview changes are looked at, however large the level is, and only when it has changed.</remarks>
internal sealed class Drafts(MapController map, IPrefabs? prefabs)
{
    // Of a repeat in a draft. More of them say nothing new, and each is drawn by itself.
    private const int MostOthers = 200;

    private readonly Dictionary<LevelPreview, Shown> _shown = [];
    private readonly List<Ghost> _ghosts = [];

    public IReadOnlyList<Ghost> Ghosts => _ghosts;

    /// <summary>Goes up when <see cref="Ghosts" /> are others or look different.</summary>
    public int Version
    {
        get;
        private set;
    }

    /// <summary>Once per frame, after the scene and the others.</summary>
    public void Update(IReadOnlyList<Somebody> others)
    {
        var sessions = map.Document.Sessions;
        var isAny = false;
        for (var i = 0; i < sessions.Count; i++)
        {
            isAny |= sessions[i].Preview != null;
        }

        if (!isAny && _shown.Count == 0)
        {
            return;
        }

        var isNew = false;
        var there = new HashSet<LevelPreview>();
        foreach (var other in map.State.Others.AreHidden ? [] : others)
        {
            if (sessions.FirstOrDefault(session => session.Work == other.Work)?.Preview is not { } preview)
            {
                continue;
            }

            there.Add(preview);
            if (!_shown.TryGetValue(preview, out var shown))
            {
                _shown.Add(preview, shown = new Shown());
            }

            prefabs?.Update(preview.Document); // Something may grow in it, which goes on by itself.
            var seen = (preview.Version, preview.Document.ContentRevision, map.Scene.Version, other.Rgb, preview.Edits.Count(edit => edit.Draft.IsOver));
            if (seen != shown.Seen || shown.Waiting.Exists(task => task.IsCompleted))
            {
                (shown.Seen, isNew) = (seen, true);
                Look(preview, shown, other.Rgb);
            }
        }

        foreach (var gone in _shown.Keys.Where(preview => !there.Contains(preview)).ToList())
        {
            _shown.Remove(gone);
            isNew = true;
        }

        if (isNew)
        {
            Version++;
            _ghosts.Clear();
            _ghosts.AddRange(_shown.Values.SelectMany(shown => shown.Ghosts));
        }
    }

    private void Look(LevelPreview preview, Shown shown, uint color)
    {
        var (document, scene) = (preview.Document, map.Scene);
        shown.Ghosts.Clear();
        shown.Waiting.Clear();
        // Whoever changes the first of a repeat changes all others.
        var repeats = new HashSet<Entity>();
        foreach (var id in preview.Changed)
        {
            var before = scene.Find(id) is { HasGeometry: true, IsHidden: false } real ? real : null;
            if (!document.Registry.TryGetEntity(id, out var entity) || document.IsHidden(entity))
            {
                AddBefore();
                continue;
            }

            for (var around = document.KindOf(entity) == LevelObjectKind.Repeat ? entity : document.Repeats.Around(entity); around is { } repeat; around = document.Repeats.Around(repeat))
            {
                repeats.Add(repeat);
            }

            if (!shown.Items.TryGetValue(id, out var item) || item.Entity != entity)
            {
                shown.Items[id] = item = new SceneObject { Id = id, Entity = entity };
            }

            scene.Show(item, document, null, document.PoseOf(entity), shown.Waiting);
            if (item.HasGeometry)
            {
                shown.Ghosts.Add(new Ghost(item, color, GhostLook.Coming));
            }

            // Only another material or name: then it is where it was, and one line around it is enough.
            if (before != null && !(before.Shape == item.Shape && (before.Shape != null ? before.Pose == item.Pose : before.Points.AsSpan().SequenceEqual(item.Points))))
            {
                AddBefore();
            }

            continue;

            void AddBefore()
            {
                if (before != null)
                {
                    shown.Ghosts.Add(new Ghost(before, color, GhostLook.Leaving));
                }
            }
        }

        shown.Ghosts.AddRange(repeats.SelectMany(repeat => scene.OthersOf(document, repeat, MostOthers, shown.Waiting)).Select(item => new Ghost(item, color, GhostLook.Coming)));
    }

    private sealed class Shown
    {
        public (long, long, int, uint, int) Seen = (-1, 0, 0, 0, 0);

        public Dictionary<StableId, SceneObject> Items
        {
            get;
        } = [];

        public List<Ghost> Ghosts
        {
            get;
        } = [];

        public List<Task> Waiting
        {
            get;
        } = [];
    }
}
