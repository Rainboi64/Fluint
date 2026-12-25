//
// LooseTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>Lets a thing fall when the level runs, and a click on what is loose lets it stand still again.</summary>
public sealed class LooseTool(IMachines? machines = null, ILocalizationManager? texts = null) : MachineTool(MachineVerb.Loose, machines, null, texts)
{
    public const string ToolId = "loose";

    private Entity? _thing;
    private (StableId Object, Entity Thing)? _chosen;
    private (LevelDocument Document, long Revision, Entity Thing, List<(Double3 From, Double3 To)> Lines)? _lines;

    private protected override string HintFor(IMapContext context)
    {
        if (_thing is not { } thing || !context.Document.Registry.IsAlive(thing))
        {
            return About;
        }

        var name = context.Document.NameOf(thing);
        var more = TakesScroll(context) ? Texts.Text("hint.scroll", "   Scroll: larger or smaller part") : "";
        if (context.Document.Registry.Has<Loose>(thing))
        {
            return Texts.Text("hint.loose.has", "{0} falls   Click: stands still again{1}", name, more);
        }

        return RoleOf(context.Document, thing) switch
        {
            Role.Carries => Texts.Text("hint.loose.carries", "{0}   Click: the whole machine is free, it falls and rolls with all that is joined to it{1}", name, more),
            Role.Joined => Texts.Text("hint.loose.joined", "{0}   Click: its machine feels its weight. To let all of it roll, scroll to what carries it{1}", name, more),
            _ => Texts.Text("hint.loose", "{0}   Click: it falls{1}", name, more)
        };
    }

    private enum Role
    {
        Alone,
        Joined,
        Carries
    }

    // Something that a joint moves stays in it. What others are joined to takes them along, also as a part of a group.
    private static Role RoleOf(LevelDocument document, Entity thing)
    {
        var (id, role) = (document.IdOf(thing), Role.Alone);
        foreach (var row in document.Registry.View<Joint>())
        {
            var joint = row.Item1;
            if (joint.Carries && joint.Part == id)
            {
                return Role.Joined;
            }

            if (role == Role.Alone && joint.Carries && document.Registry.TryGetEntity(joint.On, out var on) && PartChoice.Around(document, on).Contains(thing))
            {
                role = Role.Carries;
            }
        }

        return role;
    }

    public override bool TakesScroll(IMapContext context)
    {
        return Pointed is { } hit && context.Document.Registry.TryGetEntity(hit.Id, out var entity) && Choices(context.Document, entity).Count > 1;
    }

    private protected override bool Forget()
    {
        (_thing, _chosen, _lines) = (null, null, null);
        return false;
    }

    private protected override void Point(IMapContext context, Vector2 point, MapHit? hit)
    {
        var document = context.Document;
        if (!context.State.BeginWith.IsNone)
        {
            context.State.BeginWith = StableId.None;
        }

        if (hit is not { Id: var id } || !document.Registry.TryGetEntity(id, out var entity))
        {
            (_thing, _chosen) = (null, null);
            return;
        }

        if (_chosen?.Object != id)
        {
            _chosen = null;
        }

        _thing = _chosen?.Thing ?? ThingAt(document, entity);
        if (context.Scroll != 0 && TakesScroll(context))
        {
            var choices = Choices(document, entity);
            _thing = choices[Math.Clamp(choices.IndexOf(_thing.Value) + context.Scroll, 0, choices.Count - 1)];
            _chosen = (id, _thing.Value);
        }

        context.Hovered = document.IdOf(_thing.Value);
    }

    /// <summary>The object or the group around it that is marked as loose, or null.</summary>
    public static Entity? LooseAround(LevelDocument document, Entity entity)
    {
        return PartChoice.Around(document, entity).Where(document.Registry.Has<Loose>).Select(one => (Entity?)one).FirstOrDefault();
    }

    /// <summary>
    ///     What somebody means who points at an object: what is loose already, else what carries the machine that the object is a part of, else the whole thing. A wheel alone would only turn by its
    ///     weight, and the cart would stay in the air.
    /// </summary>
    public static Entity ThingAt(LevelDocument document, Entity entity)
    {
        var carriers = new Dictionary<StableId, StableId>();
        foreach (var row in document.Registry.View<Joint>())
        {
            if (row.Item1.Carries)
            {
                carriers.TryAdd(row.Item1.Part, row.Item1.On);
            }
        }

        // From the wheel to its axle, from there to the bed, until no joint moves it any more. Something damaged could go in a circle.
        for (var left = carriers.Count; left > 0 && LooseAround(document, entity) is null; left--)
        {
            var on = PartChoice.Around(document, entity).Select(one => carriers.GetValueOrDefault(document.IdOf(one))).FirstOrDefault(id => !id.IsNone);
            if (on.IsNone || !document.Registry.TryGetEntity(on, out var next))
            {
                break;
            }

            entity = next;
        }

        return LooseAround(document, entity) ?? PartChoice.Around(document, entity)[^1];
    }

    // From the block itself to the largest thing that can be meant.
    private static List<Entity> Choices(LevelDocument document, Entity entity)
    {
        var around = PartChoice.Around(document, entity);
        var thing = ThingAt(document, entity);
        if (!around.Contains(thing))
        {
            around.Add(thing);
        }

        return around;
    }

    private protected override void Click(IMapContext context, bool withShift)
    {
        if (_thing is not { } thing)
        {
            context.Say(Texts.Text("nothing", "There is nothing here. {0}", About));
            return;
        }

        Toggle(context, thing, Title);
    }

    /// <summary>Lets it fall, or stand still again, and selects it.</summary>
    internal static void Toggle(IMapContext context, Entity thing, string label)
    {
        var id = context.Document.IdOf(thing);
        var isLoose = context.Document.Registry.Has<Loose>(thing);
        if (context.ExecuteJson(LevelJson.Serialize(new { op = "set_loose", objects = new[] { id.ToString() }, loose = !isLoose }), label) is { Ok: true })
        {
            context.Session.Selection = LevelSelection.Of(id);
        }
    }

    private protected override void DrawMarks(IMapContext context, IMapPainter painter)
    {
        var document = context.Document;
        if (_thing is not { } thing || !document.Registry.IsAlive(thing) || document.Registry.Has<Loose>(thing))
        {
            return;
        }

        if (_lines is not { } lines || lines.Document != document || lines.Revision != document.ContentRevision || lines.Thing != thing)
        {
            _lines = lines = (document, document.ContentRevision, thing, LinesOf(document, thing));
        }

        if (lines.Lines.Count == 0)
        {
            return;
        }

        // It drops a little, again and again.
        var perPoint = painter.View.MetresPerPoint(lines.Lines[0].From.ToVector3());
        var part = Math.Min(Now * 1.2 % 1.6, 1);
        var fall = new Double3(0, -24 * perPoint * part * part, 0);
        CanvasColor color = (CanvasColor)ThemeColor.Pending with { Opacity = 0.55f };
        foreach (var (from, to) in lines.Lines)
        {
            painter.Line((from + fall).ToVector3(), (to + fall).ToVector3(), color, 1);
        }
    }
}
