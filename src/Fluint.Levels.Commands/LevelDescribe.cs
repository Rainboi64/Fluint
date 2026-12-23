//
// LevelDescribe.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-describe", "Describes the current level or some of its objects as data: names, ids, kinds, boxes in metres, materials, " +
                           "volumes, entity properties and geometry problems. Set geometry to get face and vertex ids for editing them.",
    Access = CommandAccess.Read)]
public sealed class LevelDescribe(LevelWorkspace? workspace = null, ILevelQueries? queries = null, ILevelEditor? editor = null)
    : LevelCommand<LevelDescribe.Arguments>(workspace)
{
    private const int MostWithGeometry = 10;

    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.Objects.Length == 0)
        {
            var count = Level.Objects().Count;
            if (arguments.Geometry && count > MostWithGeometry)
            {
                // An agent reads every character of the answer, and all faces of a small house are 50,000 of them.
                throw new LevelEditException("too_much", $"The geometry of all {count} objects is too long to read.",
                    "Name the objects you need, or leave geometry off.");
            }

            var level = Need(queries).Describe(Level, arguments.Geometry);
            return Answer(level, Table(level.Objects));
        }

        var objects = Need(editor).Find(Session, arguments.Objects)
            .Select(entity => Need(queries).Describe(Level, entity, arguments.Geometry)).ToList();
        return Answer(new { Objects = objects }, Table(objects));
    }

    private static string Table(IReadOnlyList<LevelObjectInfo> objects)
    {
        var text = new StringBuilder();
        foreach (var info in objects)
        {
            text.Append($"{info.Name} ({info.Kind.ToString().ToLowerInvariant()}{(info.Class == null ? "" : " " + info.Class)}{(info.Hidden == true ? ", hidden" : "")})");
            if (info.Bounds is { } box)
            {
                text.Append(CultureInfo.InvariantCulture, $"  {box.Min.X:0.###} {box.Min.Y:0.###} {box.Min.Z:0.###} to {box.Max.X:0.###} {box.Max.Y:0.###} {box.Max.Z:0.###}");
            }

            text.AppendLine(info.Problems is { Count: > 0 } problems ? $"  PROBLEM: {problems[0].Message}" : "");
        }

        return text.Append($"{objects.Count} objects").ToString();
    }

    public sealed class Arguments
    {
        [Parameter("Names or ids. Everything when left out.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("Include every face (side, normal, area, material, texture mapping) and vertex. Long, so name the objects.")]
        public bool Geometry
        {
            get;
            init;
        }
    }
}
