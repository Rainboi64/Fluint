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

[Command("map-edit", "Edit mode of the person at the screen: opens the corners, edges and faces of one block, picks some and moves, turns, scales, extrudes, insets or rounds them. They see it, " +
                     "and can take it back. level-describe with geometry gives the ids. To change a level without showing it, use level-edit with move_elements, extrude_faces and the like.",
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

        var (change, warnings) = (ChangeOf(arguments), "");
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

        if (change != null)
        {
            warnings = string.Concat(Run(person, selection, change).Select(warning => $" {warning}"));
        }

        // Only now, so that a change that is refused changes nothing at all.
        person.Selection = selection;
        Map.ElementKind = selection.Editing!.Value;
        Level.TryGetEdited(selection, out block, out solid);
        var name = Level.NameOf(block);
        ShowWork(selection, block, solid, change != null);
        var count = selection.Picked.Count();
        if (change != null)
        {
            Note(null, $"{change.Did} {{0}} of {{1}}", $"edit.did.{change.Did}", Count(selection), name);
        }
        else
        {
            Note(before, count == 0 ? "opened {1} in Edit mode" : "picked {0} of {1}", count == 0 ? "edit.did.opened" : "edit.did.picked", Count(selection), name);
        }

        return Answer(Describe(Level, selection)!, $"Edit mode in {name}, {(count == 0 ? "nothing" : Count(selection))} picked{(change == null ? "" : $" and {change.Did}")}.{warnings}");
    }

    // The change is in the person's history, but the agent did it, so it is the agent's pointer that goes there.
    private void ShowWork(LevelSelection selection, Entity block, Solid solid, bool isChanged)
    {
        if (Context.Caller.Kind != CommandCallerKind.Agent)
        {
            return;
        }

        var pose = Level.PoseOf(block);
        var picked = LevelBounds.Around(selection.Existing(solid).Picked.SelectMany(element => element.CornersIn(solid))
            .Select(corner => pose.ToWorld(solid.Position(corner)).ToVector3()));
        var middle = (picked ?? Level.BoundsOf(block))?.Center;
        if (isChanged)
        {
            Session.Work.Change([Level.IdOf(block)], middle);
        }
        else if (middle is { } place)
        {
            Session.Work.PointAt(place);
        }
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

    // One change per call, so that it is clear what a refusal is about and what one undo takes back.
    private static Change? ChangeOf(Arguments arguments)
    {
        var changes = new List<Change>();
        if (Vector("by", arguments.By) is { } by)
        {
            changes.Add(new Change("moved", selection => new MoveElementsRequest { Object = Block(selection), By = by }.Picking(selection)));
        }

        if (arguments.Rotate is { } degrees)
        {
            changes.Add(new Change("turned", selection => new RotateElementsRequest { Object = Block(selection), Degrees = degrees, Axis = arguments.Axis }.Picking(selection)));
        }

        if (Vector("scale", arguments.Scale) is { } factor)
        {
            changes.Add(new Change("scaled", selection => new ScaleElementsRequest { Object = Block(selection), Factor = factor }.Picking(selection)));
        }

        if (arguments.Extrude is { } distance)
        {
            changes.Add(new Change("extruded", selection => new ExtrudeFacesRequest { Object = Block(selection), Faces = Faces(selection), Distance = distance }));
        }

        if (arguments.Inset is { } width)
        {
            changes.Add(new Change("inset", selection => new InsetFacesRequest { Object = Block(selection), Faces = Faces(selection), Distance = width }));
        }

        if (arguments.Round is { } size)
        {
            changes.Add(new Change("rounded", selection => new RoundEdgesRequest
            {
                Object = Block(selection), Size = size, Steps = arguments.Steps,
                Edges = selection.Editing == ElementKind.Edges ? [.. selection.Edges] : [],
                Faces = selection.Editing switch
                {
                    ElementKind.Edges => null,
                    ElementKind.Faces => FaceSelector.Of(selection.Faces.AsSpan()),
                    _ => throw new LevelEditException("only_edges", "Edges can be rounded, and those around faces, but no corners.", "Say elements edges, and what to pick.")
                }
            }));
        }

        return changes.Count <= 1 ? changes.FirstOrDefault()
            : throw new LevelEditException("several_changes", $"These are {changes.Count} changes at once: {string.Join(", ", changes.Select(change => change.Did))}.",
                "Give one of by, rotate, scale, extrude, inset and round, and call again for the next. What is picked stays picked.");

        static string Block(LevelSelection selection)
        {
            return selection.Objects[0].ToString();
        }

        static FaceSelector Faces(LevelSelection selection)
        {
            return selection.Editing == ElementKind.Faces ? FaceSelector.Of(selection.Faces.AsSpan())
                : throw new LevelEditException("only_faces", "Only faces can be extruded or inset: a block is closed, so a corner or an edge alone cannot be pulled out of it.",
                    "Say elements faces, and what to pick.");
        }
    }

    // In the person's own history, so that their undo takes it back.
    private IReadOnlyList<string> Run(LevelSession person, LevelSelection selection, Change change)
    {
        if (!selection.Picked.Any())
        {
            throw new LevelEditException("nothing_picked", "Nothing is picked, so there is nothing to change.", "Say what with pick, for example pick up for the top face.");
        }

        var grid = person.Grid;
        person.Grid = grid with { Snap = false }; // These numbers were typed, and are meant.
        try
        {
            return Need(editor).Execute(person, change.Request(selection)).Warnings;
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

    /// <param name="Did">For "ann moved 1 face of crate".</param>
    /// <param name="Request">The operation for what is picked.</param>
    private sealed record Change(string Did, Func<LevelSelection, object> Request);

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

        [Parameter("Turn what is picked around its middle by this many degrees.")]
        public float? Rotate
        {
            get;
            init;
        }

        [Parameter("The axis to turn around, with rotate. Positive is counter-clockwise seen from its positive end.")]
        public LevelAxis Axis
        {
            get;
            init;
        } = LevelAxis.Y;

        [Parameter("Scale what is picked around its middle, per axis: 0.5 1 0.5 on the top of a box makes a tapered tower.")]
        public float[]? Scale
        {
            get;
            init;
        }

        [Parameter("Pull the picked faces out by this many metres, with new sides. Negative pushes in. They stay picked.")]
        public float? Extrude
        {
            get;
            init;
        }

        [Parameter("Put a smaller face inside of each picked face, with a rim this many metres wide. The inner faces are picked then.")]
        public float? Inset
        {
            get;
            init;
        }

        [Parameter("Round the picked edges, or those around the picked faces, with this radius in metres. The edges are gone then. What does not fit becomes the largest size that does.")]
        public float? Round
        {
            get;
            init;
        }

        [Parameter("How many flat parts each edge becomes, with round. 1 is a bevel.")]
        public int Steps
        {
            get;
            init;
        } = RoundEdgesRequest.UsualSteps;

        [Parameter("Leave Edit mode. The block stays selected.")]
        public bool Leave
        {
            get;
            init;
        }
    }
}
