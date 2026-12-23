//
// MapEdit.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Commands;

[Command("map-edit", "Edit mode of the person at the screen: opens the corners, edges and faces of one block, picks some and moves them. They see it, " +
                     "and can take it back. level-describe with geometry gives the ids. To change a level without showing it, use level-edit with move_elements.",
    Access = CommandAccess.Write)]
public sealed class MapEdit(LevelWorkspace? workspace = null, ILevelEditor? editor = null, ILocalizationManager? texts = null)
    : MapCommand<MapEdit.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var (person, before) = (Person, Person.Selection);
        if (person.History.Transaction != null || Map.PendingBlock != null)
        {
            throw new LevelEditException("busy", $"{Map.User} is in the middle of something.", "Try again in a moment.");
        }

        if (arguments.Leave)
        {
            person.Selection = before.Editing == null ? before : LevelSelection.Of(before.Objects);
            Note(before, "left Edit mode", "edit.did.left");
            return Answer(new { Editing = (string?)null }, "Not in Edit mode.");
        }

        var by = Vector("by", arguments.By);
        var selection = Enter(arguments, before);
        if (!Level.TryGetEdited(selection, out var block, out var solid))
        {
            throw new LevelEditException("edit_nothing", "The block that was edited is no longer there.", "Name another one.");
        }

        if (arguments.Pick.Length > 0)
        {
            var found = arguments.Pick.SelectMany(word => Find(block, solid, selection.Editing!.Value, word)).ToList();
            selection = selection.Picking(arguments.Add ? selection.Picked.Concat(found) : found);
        }

        if (by is { } way)
        {
            Move(person, selection, way);
        }

        // Only now, so that a move that is refused changes nothing at all.
        person.Selection = selection;
        Map.ElementKind = selection.Editing!.Value;
        Level.TryGetEdited(selection, out block, out solid);
        var name = Level.NameOf(block);
        var count = selection.Picked.Count();
        if (by != null)
        {
            Note(null, "moved {0} of {1}", "edit.did.moved", Count(selection), name);
        }
        else
        {
            Note(before, count == 0 ? "opened {1} in Edit mode" : "picked {0} of {1}", count == 0 ? "edit.did.opened" : "edit.did.picked", Count(selection), name);
        }

        return Answer(Describe(Level, selection)!, $"Edit mode in {name}, {(count == 0 ? "nothing" : Count(selection))} picked{(by == null ? "" : " and moved")}.");
    }

    /// <summary>What the person has open in Edit mode, or null.</summary>
    internal static object? Describe(LevelDocument level, LevelSelection selection)
    {
        const int most = 40;
        if (!level.TryGetEdited(selection, out var block, out var solid))
        {
            return null;
        }

        var pose = level.PoseOf(block);
        var picked = selection.Existing(solid).Picked.ToList();
        return new
        {
            Editing = level.NameOf(block),
            Elements = selection.Editing,
            Picked = picked.Take(most).Select(element => new
            {
                Id = element.ToString(),
                Corners = element.CornersIn(solid).Select(corner => pose.ToWorld(solid.Position(corner)).ToVector3())
            }),
            NotListed = picked.Count > most ? picked.Count - most : (int?)null
        };
    }

    internal static string Count(LevelSelection selection)
    {
        var (count, kind) = (selection.Picked.Count(), selection.Editing.ToString()!.ToLowerInvariant());
        return $"{count} {(count == 1 ? kind[..^1] : kind)}";
    }

    private LevelSelection Enter(Arguments arguments, LevelSelection now)
    {
        IReadOnlyList<StableId> objects = arguments.Block is { } name ? [.. Need(editor).Find(Session, name).Select(Level.IdOf)] : now.Objects;
        var isSame = now.Editing != null && objects.SequenceEqual(now.Objects) && Level.TryGetEdited(now, out _, out _);
        var selection = isSame ? now : SolidElements.Enter(Level, objects, arguments.Elements ?? Map.ElementKind);
        Level.TryGetEdited(selection, out _, out var solid);
        return selection.Existing(solid).As(arguments.Elements ?? selection.Editing!.Value, solid);
    }

    // The same words as in the parameters of level-edit, with "all" and "none" for every kind.
    private IEnumerable<SolidElement> Find(Entity block, Solid solid, ElementKind kind, string word)
    {
        switch (word)
        {
            case "none":
                return [];
            case "all":
                return SolidElements.Of(solid, kind);
        }

        if (kind == ElementKind.Faces && !int.TryParse(word, out _))
        {
            var side = word switch { "top" => "up", "bottom" => "down", _ => word };
            var pose = Level.PoseOf(block);
            return Enum.TryParse<LevelDirection>(side, true, out var direction)
                ? solid.Faces.Where(face => LevelAxes.Nearest(pose.DirectionToWorld(solid.Normal(face)).ToVector3()) == direction).Select(face => SolidElement.Face(face.Id))
                : throw Unknown();
        }

        var ids = word.Split('-').Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : -1).ToArray();
        var element = (kind, ids) switch
        {
            (ElementKind.Corners, [var id]) => SolidElement.Corner(id),
            (ElementKind.Edges, [var a, var b]) => SolidElement.Of(new SolidEdge(a, b)),
            (ElementKind.Faces, [var id]) => SolidElement.Face(id),
            _ => throw Unknown()
        };
        return SolidElements.Of(solid, kind).Contains(element) ? [element] : throw Unknown();

        LevelEditException Unknown()
        {
            var there = SolidElements.Of(solid, kind).ToList();
            var kinds = kind.ToString().ToLowerInvariant();
            return new LevelEditException("unknown_element", $"{Level.NameOf(block)} has no {kinds} \"{word}\".",
                $"There are {string.Join(", ", there.Take(40))}{(there.Count > 40 ? " …" : "")}, \"all\" and \"none\"{(kind == ElementKind.Faces ? ", and directions like \"up\"" : "")}.");
        }
    }

    // In the person's own history, so that their undo takes it back.
    private void Move(LevelSession person, LevelSelection selection, Vector3 by)
    {
        if (!selection.Picked.Any())
        {
            throw new LevelEditException("nothing_picked", "Nothing is picked, so there is nothing to move.", "Say what with pick, for example pick up for the top face.");
        }

        var grid = person.Grid;
        person.Grid = grid with { Snap = false }; // These numbers were typed, and are meant.
        try
        {
            Need(editor).Execute(person, new MoveElementsRequest
            {
                Object = selection.Objects[0].ToString(), By = by, Vertices = selection.Vertices, Edges = selection.Edges,
                Faces = selection.Faces.IsEmpty ? null : FaceSelector.Of(selection.Faces.AsSpan())
            });
        }
        finally
        {
            person.Grid = grid;
        }
    }

    private void Note(LevelSelection? before, string english, string name, params string[] values)
    {
        if (before != null && ReferenceEquals(before, Person.Selection))
        {
            return;
        }

        var text = texts?.Fetch($"map.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i]);
        }

        Map.Note = new MapNote(Person, $"{Context.Caller.Name} {text}", before);
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of the block. Left out: the one that is open, or the one the person has selected.")]
        public string? Block
        {
            get;
            init;
        }

        [Parameter("What to pick. When it changes, what was picked is kept in the other form.")]
        public ElementKind? Elements
        {
            get;
            init;
        }

        [Parameter("What to pick: ids of corners or faces, edges like 0-1, directions like up for faces, \"all\" or \"none\".")]
        public string[] Pick
        {
            get;
            init;
        } = [];

        [Parameter("Keep what is picked already.")]
        public bool Add
        {
            get;
            init;
        }

        [Parameter("Move what is picked by this much: x (east), y (up), z (south), in metres.")]
        public float[]? By
        {
            get;
            init;
        }

        [Parameter("Leave Edit mode. The block stays selected.")]
        public bool Leave
        {
            get;
            init;
        }
    }
}
