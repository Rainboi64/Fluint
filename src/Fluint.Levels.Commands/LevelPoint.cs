//
// LevelPoint.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[CommandThread(CommandThread.Caller)]
[Command("level-point", "Moves your cursor to objects or to a place, with a few words beside it if you like, such as \"stairs here?\". Everybody who looks at the level sees it. " +
                        "It goes by itself to what you edit or describe, so use this only to show something. Nothing in the level changes, and nobody's camera moves.",
    Access = CommandAccess.Write)]
public sealed class LevelPoint(LevelWorkspace? workspace = null, ILevelEditor? editor = null, IPrefabs? prefabs = null, IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelPoint.Arguments>(workspace, prefabs, dispatcher)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var at = Vector("at", arguments.At);
        if (at != null == arguments.Objects.Length > 0)
        {
            throw new LevelEditException("invalid_place", at == null ? "There is nothing to point at." : "These are two places.",
                "Give either objects or at.");
        }

        var chosen = arguments.Objects.Length == 0 ? [] : Need(editor).Find(Session, arguments.Objects);
        var place = at ?? chosen.Select(Level.BoundsOf).Aggregate((LevelBounds?)null, LevelBounds.Union)?.Center
            ?? throw new LevelEditException("invalid_place", $"{string.Join(", ", arguments.Objects)} has no place in the level.", "Give at instead.");
        if (!LevelWork.IsPlace(place))
        {
            throw new LevelEditException("invalid_place", "This is too far away.", "Give three numbers in metres: x (east), y (up), z (south).");
        }

        Session.Work.PointAt(place, arguments.Note, null, chosen.Count == 1 ? Level.IdOf(chosen[0]) : default);
        var pointer = Session.Work.Pointer!;
        return Answer(new { At = pointer.Position, Note = pointer.Note.Length > 0 ? pointer.Note : null },
            $"Points at {(chosen.Count > 0 ? string.Join(", ", chosen.Take(5).Select(Level.NameOf)) : Whereabouts.Text(place))}{(pointer.Note.Length > 0 ? $": {pointer.Note}" : "")}.");
    }

    public sealed class Arguments
    {
        [Parameter("Names or ids. The cursor goes to the middle of them.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("A place instead: x (east), y (up), z (south), in metres.")]
        public float[]? At
        {
            get;
            init;
        }

        [Parameter("A few words to show beside the cursor until it moves on, at most 80 characters.")]
        public string? Note
        {
            get;
            init;
        }
    }
}
