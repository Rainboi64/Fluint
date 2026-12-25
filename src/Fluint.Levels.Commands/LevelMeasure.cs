//
// LevelMeasure.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[CommandThread(CommandThread.Caller)]
[Command("level-raycast", "Follows a straight line through the level and lists the solids it goes into, nearest first, with the face and the point " +
                          "in metres. Good for questions like \"how high is the ceiling here\" or \"can this lamp see the door\".",
    Access = CommandAccess.Read)]
public sealed class LevelRaycast(LevelWorkspace? workspace = null, ILevelQueries? queries = null, IPrefabs? prefabs = null, IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelRaycast.Arguments>(workspace, prefabs, dispatcher)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var hits = Need(queries).Raycast(Level, RequiredVector("from", arguments.From), RequiredVector("direction", arguments.Direction));
        return Answer(new { Hits = hits }, hits.Count == 0
            ? "It hits nothing."
            : string.Join('\n', hits.Select(hit => string.Create(CultureInfo.InvariantCulture,
                $"{hit.Distance:0.###} m: {hit.Name}, face {hit.Face} ({hit.Side.ToString().ToLowerInvariant()})"))));
    }

    public sealed class Arguments
    {
        [Parameter("Start: x y z in metres. By name on the console: --from 1 --from 2 --from 3.")]
        public required float[] From
        {
            get;
            init;
        }

        [Parameter("Direction: x y z, any length. 0 -1 0 is straight down.")]
        public required float[] Direction
        {
            get;
            init;
        }
    }
}

[CommandThread(CommandThread.Caller)]
[Command("level-in-box", "Lists the objects that reach into a box given by two corners.", Access = CommandAccess.Read)]
public sealed class LevelInBox(LevelWorkspace? workspace = null, ILevelQueries? queries = null, IPrefabs? prefabs = null, IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelInBox.Arguments>(workspace, prefabs, dispatcher)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var box = LevelBounds.FromCorners(RequiredVector("min", arguments.Min), RequiredVector("max", arguments.Max));
        var found = Need(queries).InBox(Level, box, arguments.Whole)
            .Select(entity => new LevelObjectName(Level.IdOf(entity), Level.NameOf(entity))).ToList();
        return Answer(new { Objects = found }, found.Count == 0 ? "Nothing is there." : string.Join(", ", found.Select(name => name.Name)));
    }

    public sealed class Arguments
    {
        [Parameter("One corner: x y z in metres.")]
        public required float[] Min
        {
            get;
            init;
        }

        [Parameter("The opposite corner: x y z in metres.")]
        public required float[] Max
        {
            get;
            init;
        }

        [Parameter("Only objects that are inside completely.")]
        public bool Whole
        {
            get;
            init;
        }
    }
}

[CommandThread(CommandThread.Caller)]
[Command("level-compare", "Tells whether two solids are apart (and how far), touch, or overlap (and by how much).", Access = CommandAccess.Read)]
public sealed class LevelCompare(LevelWorkspace? workspace = null, ILevelQueries? queries = null, ILevelEditor? editor = null, IPrefabs? prefabs = null, IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelCompare.Arguments>(workspace, prefabs, dispatcher)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var first = Need(editor).Find(Session, arguments.First)[0];
        var second = Need(editor).Find(Session, arguments.Second)[0];
        PointAt([first, second]);
        var info = Need(queries).Compare(Level, first, second);
        return Answer(info, info.Relation switch
        {
            SolidRelation.Apart => string.Create(CultureInfo.InvariantCulture, $"They are {info.Gap:0.####} m apart."),
            SolidRelation.Touching => "They touch without overlapping.",
            _ => string.Create(CultureInfo.InvariantCulture, $"They overlap by {info.OverlapVolume:0.####} cubic metres.")
        });
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a solid.")]
        public required string First
        {
            get;
            init;
        }

        [Parameter("Name or id of another solid.")]
        public required string Second
        {
            get;
            init;
        }
    }
}
