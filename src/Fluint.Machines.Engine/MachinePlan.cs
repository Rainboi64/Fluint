//
// MachinePlan.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>A joint as it is in the level, and what became of it.</summary>
internal sealed class PlannedJoint(Entity entity, StableId id, string name, Joint joint, Pose pose)
{
    public Entity Entity => entity;

    public StableId Id => id;

    public string Name => name;

    public Joint Joint => joint;

    public Pose Pose => pose;

    /// <summary>In radians or metres per second, or null without a motor.</summary>
    public double? Motor;

    /// <summary>Where the motor goes to and stays, in radians or metres, or null when it goes on and on.</summary>
    public double? To;

    /// <summary>The most that the motor can give in N·m or N, or 0 when it always keeps its speed.</summary>
    public double Strongest;

    /// <summary>In N·m or N, and for each radian or metre per second.</summary>
    public double Friction, Damping;

    /// <summary>The motor lets go when it is faster than this, in radians or metres per second. 0 for never.</summary>
    public double LetsGo;

    /// <summary>The spring in it, or none: in N·m for each radian or N for each metre, and where it is relaxed in radians or metres.</summary>
    public double Stiffness, Relaxed;

    public Mechanism? Mechanism;

    /// <summary>Its part in the calculation of a hinge, slider or fixed joint. Null when it is not used.</summary>
    public MechanismJoint? Used;

    /// <summary>What it demands, for all that is not simply a way to move.</summary>
    public Rule? Rule;

    /// <summary>For a cam. It is also the <see cref="Rule" />, unless the machine feels its weight.</summary>
    public CamRule? Cam;

    public string PartName = "", OnName = "";

    public string Unit => joint.Kind == JointKind.Slider ? "m" : "°";
}

/// <summary>The machines of a level, read once and used until something about them changes.</summary>
internal sealed class MachinePlan
{
    /// <summary>Without a motor of its own a joint goes to a place this fast, in radians or metres per second: 30 turns in a minute.</summary>
    public const double UsualTurning = Math.PI, UsualSpeed = 0.3;

    private const double SameDirection = 1e-4;

    private readonly LevelDocument _document;
    private readonly IMatter? _matter;
    private readonly IAirflow? _airflow;
    private readonly Dictionary<Link, List<Entity>> _objectsOf = [];
    private readonly Dictionary<Mechanism, Mass[]> _masses = [];
    private readonly Dictionary<Entity, int> _bodyOf = [];
    private ILookup<Entity, Entity>? _membersOf;
    private readonly List<Double3> _directions = [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)];
    private readonly List<(StableId Id, object Value)> _signature = [];

    private MachinePlan(LevelDocument document, IMatter? matter, IAirflow? airflow)
    {
        (_document, _matter, _airflow, Air) = (document, matter, airflow, document.AirNow);
    }

    public List<PlannedJoint> Joints { get; } = [];

    public Dictionary<StableId, PlannedJoint> ById { get; } = [];

    /// <summary>What moves, with the link that says how.</summary>
    public List<(MovingPart Part, Link Link, Mechanism Mechanism)> Parts { get; } = [];

    public List<Mechanism> Mechanisms { get; } = [];

    /// <summary>Those that feel their weight: with a part that is marked as loose, a motor that has a strongest force, or a spring.</summary>
    public HashSet<Mechanism> Weighed { get; } = [];

    /// <summary>The joints whose motor can let go.</summary>
    public IReadOnlyList<PlannedJoint> LettingGo { get; private set; } = [];

    public List<MachineProblem> Problems { get; } = [];

    /// <summary>In how many ways the machines can move and all that is wrong with them, when somebody has asked for that already.</summary>
    public (int Freedom, IReadOnlyList<MachineProblem> Problems)? Findings
    {
        get;
        set;
    }

    /// <summary>What stands on wheels that turn, and the revision of the level for which that was looked up: the ground is no part of the machine, and can come and go.</summary>
    public (long Revision, IReadOnlyList<MachineProblem> Problems)? Standing
    {
        get;
        set;
    }

    /// <summary>What two solids share where they are at rest. A pin that is in its hole stays there, so <see cref="OverlapCheck" /> asks for the same again and again.</summary>
    public ConcurrentDictionary<(SolidSurface, Pose, SolidSurface, Pose), double> SharedAtRest { get; } = [];

    /// <summary>The blocks as triangles. They only move while the machine runs.</summary>
    public ConcurrentDictionary<Solid, SolidSurface> Surfaces { get; } = new(ReferenceEqualityComparer.Instance);

    public static MachinePlan Read(LevelDocument document, IMatter? matter, IAirflow? airflow)
    {
        var plan = new MachinePlan(document, matter, airflow);
        plan.ReadJoints();
        plan.Build();
        plan.LettingGo = [.. plan.Joints.Where(joint => joint is { LetsGo: > 0, Used: not null, Mechanism: not null })];
        return plan;
    }

    /// <summary>Whether two plans are about the same joints and the same moving things. Motors may differ.</summary>
    public bool IsSameMachine(MachinePlan other)
    {
        return _signature.Count == other._signature.Count && _signature.SequenceEqual(other._signature);
    }

    private void ReadJoints()
    {
        var registry = _document.Registry;
        var found = new List<(StableId Id, Entity Entity, Joint Joint)>();
        foreach (var row in registry.View<Joint>())
        {
            found.Add((_document.IdOf(row.Entity), row.Entity, row.Item1));
        }

        foreach (var (id, entity, joint) in found.Where(one => !one.Id.IsNone).OrderBy(one => one.Id))
        {
            var pose = _document.PoseOf(entity);
            var planned = new PlannedJoint(entity, id, _document.NameOf(entity), joint, pose)
            {
                PartName = Name(joint.Part) ?? "?", OnName = joint.On.IsNone ? "the level" : Name(joint.On) ?? "?"
            };
            ReadParts(_document, planned);

            Joints.Add(planned);
            ById.Add(id, planned);
            _signature.Add((id, joint));
            _signature.Add((id, pose));
            Sign<JointLimits>(id, entity);
            Sign<GearPair>(id, entity);
            Sign<Cable>(id, entity);
        }

        string? Name(StableId id)
        {
            return registry.TryGetEntity(id, out var entity) ? _document.NameOf(entity) : null;
        }
    }

    /// <summary>Reads what may be another one while a machine runs: its motor, its spring and its friction.</summary>
    public static void ReadParts(LevelDocument document, PlannedJoint planned)
    {
        var (entity, joint) = (planned.Entity, planned.Joint);
        (planned.Motor, planned.To, planned.Strongest, planned.LetsGo, planned.Stiffness, planned.Relaxed, planned.Friction, planned.Damping) = (null, null, 0, 0, 0, 0, 0, 0);
        if (document.TryGetNow<Motor>(entity, out var motor) && joint.Kind is JointKind.Hinge or JointKind.Slider && float.IsFinite(motor.Speed))
        {
            planned.Motor = ToOwn(joint.Kind, motor.Speed);
            planned.Strongest = motor.Strongest > 0 && float.IsFinite(motor.Strongest) ? motor.Strongest : 0;
            // One that always keeps its speed cannot let go of it.
            planned.LetsGo = planned.Strongest > 0 && motor.LetsGo > 0 && float.IsFinite(motor.LetsGo) ? ToOwn(joint.Kind, motor.LetsGo) : 0;
        }

        if (planned.Motor != null && document.TryGetNow<MotorPlace>(entity, out var goal) && float.IsFinite(goal.To))
        {
            planned.To = goal.To * (joint.Kind == JointKind.Slider ? 1 : Math.PI / 180);
            if (planned.Motor == 0 && document.Motion.IsChanged(entity, typeof(MotorPlace), out _))
            {
                planned.Motor = joint.Kind == JointKind.Slider ? UsualSpeed : UsualTurning; // A script sends it somewhere, and nobody has said how fast.
            }
        }

        if (document.TryGetNow<JointSpring>(entity, out var spring) && joint.Kind is JointKind.Hinge or JointKind.Slider && spring.Stiffness > 0 && float.IsFinite(spring.Stiffness) && float.IsFinite(spring.Relaxed))
        {
            var angle = joint.Kind == JointKind.Slider ? 1 : Math.PI / 180;
            (planned.Stiffness, planned.Relaxed) = (spring.Stiffness / angle, spring.Relaxed * angle);
        }

        if (document.TryGetNow<JointResistance>(entity, out var resistance))
        {
            planned.Friction = float.IsFinite(resistance.Friction) ? Math.Max(0, resistance.Friction) : 0;
            planned.Damping = float.IsFinite(resistance.Damping) ? Math.Max(0, resistance.Damping) / ToOwn(joint.Kind, 1) : 0;
        }
    }

    private void Sign<T>(StableId id, Entity entity) where T : struct
    {
        if (_document.Registry.TryGet<T>(entity, out var value))
        {
            _signature.Add((id, value));
        }
    }

    /// <summary>From what a person says to what is calculated with.</summary>
    public static double ToOwn(JointKind kind, double speed)
    {
        return kind == JointKind.Slider ? speed : speed * Math.Tau / 60;
    }

    // ---------------------------------------------------------------------------------------------------------
    // From joints to mechanisms
    // ---------------------------------------------------------------------------------------------------------

    private void Build()
    {
        if (Joints.Count == 0)
        {
            return;
        }

        var registry = _document.Registry;
        var usable = Joints.Where(IsComplete).ToList();
        var movers = new Dictionary<Entity, int>();
        foreach (var joint in usable.Where(joint => joint.Joint.Carries))
        {
            movers.TryAdd(Entity(joint.Joint.Part), movers.Count + 1);
        }

        // Something loose that carries others is a part too. No joint says how it moves, so everything that hangs on it may move freely.
        var joined = movers.Count;
        foreach (var carrier in new LooseMarks(_document).Carriers)
        {
            movers.TryAdd(carrier, movers.Count + 1);
        }


        var links = Enumerable.Range(0, movers.Count + 1).Select(_ => new Link()).ToArray();
        var ends = new Dictionary<PlannedJoint, (int Part, int On)>();
        foreach (var joint in usable)
        {
            var (part, on) = (BodyOf(Entity(joint.Joint.Part)), joint.Joint.On.IsNone ? 0 : BodyOf(Entity(joint.Joint.On)));
            if (part == on)
            {
                Problem("same_part", part == 0
                    ? $"{joint.Name} joins {joint.PartName} and {joint.OnName}, and neither of them can move. Give at least one of them a hinge or a slider."
                    : $"{joint.Name} joins {joint.PartName} and {joint.OnName}, which move as one part.",
                    Says.That("same_part", "{0} does nothing.", LocalText.Called(joint.Name)),
                    part == 0 ? Says.That("same_part.still", "Neither {0} nor {1} can move.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)) : Says.That("same_part.why", "{0} and {1} move as one part.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), joint);
                continue;
            }

            ends.Add(joint, (part, on));
        }

        HashSet<int> marked = [.. movers.Where(pair => IsMarked(pair.Key)).Select(pair => pair.Value)];
        BuildTree(links, ends, [.. movers.Keys], marked, joined);
        CollectObjects(links, movers);
        BuildMechanisms(links, ends, marked);
        CollectParts(links, movers);
        return;

        Entity Entity(StableId id)
        {
            registry.TryGetEntity(id, out var entity);
            return entity;
        }

        // An object goes with the nearest thing around it that a joint moves.
        int BodyOf(Entity entity)
        {
            var seen = new HashSet<Entity>();
            for (Entity? current = entity; current is { } item && seen.Add(item); current = _document.GroupOf(item))
            {
                if (movers.TryGetValue(item, out var index))
                {
                    return index;
                }

                if (registry.Has<Loose>(item))
                {
                    return 0; // It lies on what is around it and is not a piece of it.
                }
            }

            return 0;
        }

        bool IsComplete(PlannedJoint joint)
        {
            var (part, on) = (registry.TryGetEntity(joint.Joint.Part, out _), joint.Joint.On.IsNone || registry.TryGetEntity(joint.Joint.On, out _));
            if (!part || !on)
            {
                Problem("missing_part", $"{joint.Name} joins something that is not there any more: {(part ? $"what {joint.PartName} moved on" : "the part that it moved")} is gone. Delete the joint, or give it another part with set_joint.",
                    Says.That("missing_part", "{0} holds on to something that is gone.", LocalText.Called(joint.Name)),
                    part ? Says.That("missing_part.on", "What {0} moved on is not there any more.", LocalText.Called(joint.PartName)) : Says.That("missing_part.part", "What it moved is not there any more."), joint);
                return false;
            }

            var isWhole = joint.Joint.Kind switch
            {
                JointKind.Gears => registry.TryGet<GearPair>(joint.Entity, out var gears) && gears is { Teeth: > 0, OnTeeth: > 0 },
                JointKind.Cable => registry.TryGet<Cable>(joint.Entity, out var cable) && float.IsFinite(cable.Radius) && float.IsFinite(cable.OnRadius),
                _ => true
            };
            if (!isWhole)
            {
                Problem("incomplete", $"{joint.Name} does not say how {(joint.Joint.Kind == JointKind.Gears ? "many teeth the gears have" : "the cable runs")}.",
                    Says.That("incomplete", "{0} is not finished.", LocalText.Called(joint.Name)),
                    joint.Joint.Kind == JointKind.Gears ? Says.That("incomplete.gears", "It does not say how many teeth the gears have.") : Says.That("incomplete.cable", "It does not say how the cable runs."), joint);
            }

            return isWhole;
        }
    }

    // Which joint leads to which part. What closes a loop is left over and becomes a rule.
    private void BuildTree(Link[] links, Dictionary<PlannedJoint, (int Part, int On)> ends, Entity[] bodies, HashSet<int> marked, int joined)
    {
        var leader = Enumerable.Range(0, links.Length).ToArray();
        var next = links.Select(_ => new List<(PlannedJoint Joint, int Other)>()).ToArray();
        // Fixed ones first, because they need no number. Then the motors, whose number is known.
        foreach (var joint in ends.Keys.Where(joint => joint.Joint.Carries).OrderBy(joint => joint.Joint.Kind == JointKind.Fixed ? 0 : joint.Motor != null ? 1 : 2).ThenBy(joint => joint.Id))
        {
            ReadLimits(joint, out var limits);
            joint.Used = new MechanismJoint { Name = joint.Name, Kind = joint.Joint.Kind, Point = joint.Pose.Position, Axis = AxisOf(joint), Limits = limits };
            var (part, on) = ends[joint];
            (joint.Used.Part, joint.Used.On) = (links[part], links[on]);
            if (Find(part) == Find(on))
            {
                continue;
            }

            leader[Find(part)] = Find(on);
            next[part].Add((joint, on));
            next[on].Add((joint, part));
        }

        var isPlaced = new bool[links.Length];
        // First what hangs on the level. Of a machine that does not, what carries it comes before all else, or something that is loose.
        foreach (var start in Enumerable.Range(0, links.Length).OrderBy(index => index == 0 ? 0 : index > joined ? 1 : marked.Contains(index) ? 2 : 3))
        {
            if (isPlaced[start])
            {
                continue;
            }

            isPlaced[start] = true;
            if (marked.Contains(start))
            {
                _ = new FreeBase(links[start], links[0], _document.NameOf(bodies[start - 1]));
            }
            else if (start > 0)
            {
                links[start].Parent = links[0];
                var circle = ends.Where(pair => pair.Key.Joint.Carries && Find(pair.Value.Part) == Find(start)).Select(pair => pair.Key).ToArray();
                Problem("nothing_holds", $"{List(circle.Select(joint => joint.PartName).Distinct())} are only joined to each other, and nothing joins them to the level. {_document.NameOf(bodies[start - 1])} stands still so that the others can move. Join it to the level, or mark it as loose so that the machine falls and rolls as a whole.",
                    Says.That("nothing_holds", "Nothing holds {0}.", List(circle.Select(joint => LocalText.Called(joint.PartName)).Distinct())), Says.That("nothing_holds.why", "The parts are only joined to each other."), circle);
                Problems[^1] = Problems[^1] with { Part = _document.IdOf(bodies[start - 1]) };
            }

            var waiting = new Queue<int>([start]);
            while (waiting.TryDequeue(out var index))
            {
                foreach (var (joint, other) in next[index].Where(pair => !isPlaced[pair.Other]))
                {
                    var link = links[other];
                    (isPlaced[other], link.Parent) = (true, links[index]);
                    if (joint.Joint.Kind != JointKind.Fixed)
                    {
                        link.Way = joint.Used!.Way = new Way(joint.Used, ends[joint].Part == other);
                    }

                    link.Path = link.Way is { } way ? [.. links[index].Path, way] : links[index].Path;
                    waiting.Enqueue(other);
                }
            }
        }

        return;

        int Find(int index)
        {
            while (leader[index] != index)
            {
                index = leader[index] = leader[leader[index]];
            }

            return index;
        }

        void ReadLimits(PlannedJoint joint, out (double, double)? limits)
        {
            var scale = joint.Joint.Kind == JointKind.Slider ? 1 : Math.PI / 180;
            limits = _document.Registry.TryGet<JointLimits>(joint.Entity, out var own) && own.Least <= own.Most ? (own.Least * scale, own.Most * scale) : null;
        }
    }

    // Nearly the same direction is the same direction: a level stores them with six digits, and a loop needs them exactly.
    private Double3 AxisOf(PlannedJoint joint)
    {
        var axis = joint.Pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized();
        foreach (var known in _directions)
        {
            if (Double3.Cross(axis, known).Length < SameDirection)
            {
                return Double3.Dot(axis, known) > 0 ? known : -known;
            }
        }

        _directions.Add(axis);
        return axis;
    }

    private void BuildMechanisms(Link[] links, Dictionary<PlannedJoint, (int Part, int On)> ends, HashSet<int> marked)
    {
        // What stands still joins nothing: two machines on the same floor do not depend on each other.
        var leader = Enumerable.Range(0, links.Length).ToArray();
        foreach (var (part, on) in ends.Values.Where(pair => pair is { Part: > 0, On: > 0 }))
        {
            leader[Find(part)] = Find(on);
        }

        var order = Enumerable.Range(1, links.Length - 1).OrderBy(index => Depth(links[index])).ToLookup(Find);
        var jointsOf = ends.ToLookup(pair => Find(pair.Value.Part > 0 ? pair.Value.Part : pair.Value.On), pair => pair.Key);
        foreach (var group in order)
        {
            var own = group.Select(index => links[index]).ToArray();
            var joints = jointsOf[group.Key].OrderBy(joint => joint.Id).ToList();
            foreach (var joint in joints.Where(joint => joint.Joint.Carries && joint.Used!.Way == null && !IsInTree(joint)))
            {
                joint.Rule = joint.Used!.Loop = new Loop(joint.Used, joint.Used.Part, joint.Used.On);
            }

            foreach (var joint in joints.Where(joint => !joint.Joint.Carries && joint.Joint.Kind != JointKind.Cam))
            {
                joint.Rule = RuleOf(joint, links[ends[joint].Part], links[ends[joint].On]);
            }

            // What feels its weight can lift off from an outline, so there it is no rule.
            var isWeighed = group.Any(marked.Contains) || joints.Exists(MakesHeavy);
            foreach (var joint in joints.Where(joint => joint.Joint.Kind == JointKind.Cam))
            {
                joint.Cam = CamOf(joint, links, ends[joint].Part, ends[joint].On);
                joint.Rule = isWeighed ? null : joint.Cam;
            }

            var free = Array.Find(own, link => link.Base != null)?.Base;
            if (free != null)
            {
                free.Use(WeightOf(free.Root) is { Kilograms: > 0 } mass ? mass.Middle : joints.Find(joint => joint.Used != null)?.Used!.Point ?? default);
                own = [.. free.Between, .. own];
            }

            var mechanism = new Mechanism(links[0], own, [.. own.Select(link => link.Way).OfType<Way>()], [.. joints.Select(joint => joint.Rule).OfType<Rule>()],
                [.. joints.Select(joint => joint.Used).OfType<MechanismJoint>()], isWeighed ? [.. joints.Select(joint => joint.Cam).OfType<CamRule>()] : [], free);
            foreach (var joint in joints)
            {
                joint.Mechanism = mechanism;
            }

            Mechanisms.Add(mechanism);
        }

        int Find(int index)
        {
            while (leader[index] != index)
            {
                index = leader[index] = leader[leader[index]];
            }

            return index;
        }

        static int Depth(Link link)
        {
            var depth = 0;
            for (var current = link.Parent; current != null; current = current.Parent)
            {
                depth++;
            }

            return depth;
        }

        static bool IsInTree(PlannedJoint joint)
        {
            // Only a fixed one is in the tree without a way.
            return joint.Joint.Kind == JointKind.Fixed && ((joint.Used!.Part.Parent == joint.Used.On && joint.Used.Part.Way == null) || (joint.Used.On.Parent == joint.Used.Part && joint.Used.On.Way == null));
        }
    }

    private Rule? RuleOf(PlannedJoint joint, Link part, Link on)
    {
        var registry = _document.Registry;
        var axis = AxisOf(joint);
        var form = new MechanismJoint { Name = joint.Name, Kind = joint.Joint.Kind, Point = joint.Pose.Position, Axis = axis };
        if (registry.TryGet<GearPair>(joint.Entity, out var pair))
        {
            var (center, other) = Middles(joint, part, on, pair.Other, true, true);
            var gears = new Gears(form, part, on, center, other, pair.Teeth, pair.OnTeeth, pair.Inside);
            if (gears.IsParallel && Double3.Cross(other - center, axis).Length > 1e-6)
            {
                return gears;
            }

            Problem("gear_axes", $"The gears {joint.PartName} and {joint.OnName} do not turn about parallel axes next to each other, so {joint.Name} cannot join them.",
                Says.That("gear_axes", "{0} and {1} cannot turn each other.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), Says.That("gear_axes.why", "They do not turn about parallel axes next to each other."), joint);
            return null;
        }

        registry.TryGet<Cable>(joint.Entity, out var cable);
        var (from, to) = Middles(joint, part, on, cable.Other, cable.Radius != 0, cable.OnRadius != 0);
        var rule = new CableRule(form, part, on, from, to, cable.Radius, cable.OnRadius);
        if (rule is { Fits: true, IsUsable: true })
        {
            return rule;
        }

        Problem(rule.Fits ? "cable_axes" : "cable_short", rule.Fits
            ? $"The cable {joint.Name} lies on a wheel, but something between its ends turns about another direction than that wheel."
            : $"There is no room for the cable {joint.Name} between {joint.PartName} and {joint.OnName}.",
            Says.That("cable", "The cable {0} cannot run.", LocalText.Called(joint.Name)),
            rule.Fits ? Says.That("cable_axes.why", "Something between its ends turns about another direction than its wheel.") : Says.That("cable_short.why", "There is no room for it between {0} and {1}.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), joint);
        return null;
    }

    // A wheel turns about its hinge. When the joint says nearly the same place, it means that.
    private static (Double3 Center, Double3 Other) Middles(PlannedJoint joint, Link part, Link on, Layer.Mathematics.Vector3 other, bool isWheel, bool isOtherWheel)
    {
        Double3 center = joint.Pose.Position;
        var far = center + joint.Pose.DirectionToWorld(other);
        return (isWheel ? OnAxis(part, center) : center, isOtherWheel ? OnAxis(on, far) : far);

        static Double3 OnAxis(Link link, Double3 point)
        {
            if (link.Path.Length == 0 || link.Base != null || link.Path[^1] is not { Slides: false } way)
            {
                return point;
            }

            var hinge = way.Joint;
            var foot = hinge.Point + hinge.Axis * Double3.Dot(point - hinge.Point, hinge.Axis);
            return (foot - point).Length < 1e-5 ? foot : point;
        }
    }

    private static bool MakesHeavy(PlannedJoint joint)
    {
        return joint is { Strongest: > 0 } or { Stiffness: > 0, Used: not null };
    }

    private CamRule? CamOf(PlannedJoint joint, Link[] links, int part, int on)
    {
        var axis = AxisOf(joint);
        var (u, v) = PolygonMath.PlaneAxes(axis);
        var (own, other) = (OutlineOf(joint.Joint.Part, part), OutlineOf(joint.Joint.On, on));
        if (own == null || other == null)
        {
            Problem("cam_outline", $"The plane of {joint.Name} does not cut {(own == null ? joint.PartName : joint.OnName)}, so there is no outline. Its position has to be where both are, and its axis at right angles to the outline.",
                Says.That("cam_outline", "{0} cannot ride on {1}.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), Says.That("cam_outline.why", "The plane of {0} misses {1}.", LocalText.Called(joint.Name), LocalText.Called(own == null ? joint.PartName : joint.OnName)), joint);
            return null;
        }

        var cam = new CamRule(new MechanismJoint { Name = joint.Name, Kind = JointKind.Cam, Point = joint.Pose.Position, Axis = axis }, links[part], links[on], own, other);
        if (cam.IsFlat)
        {
            return cam;
        }

        Problem("cam_axes", $"{joint.PartName} cannot ride on {joint.OnName}, because they do not stay in one plane: hinges have to turn about the axis of {joint.Name}, and sliders go at right angles to it.",
            Says.That("cam_axes", "{0} cannot ride on {1}.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), Says.That("cam_axes.why", "They do not stay in one plane."), joint);
        return null;

        // Of what is named and moves with that link. A wheel in a group can have a hinge of its own.
        Outline? OutlineOf(StableId id, int body)
        {
            if (!_document.Registry.TryGetEntity(id, out var entity))
            {
                return null;
            }

            _membersOf ??= _document.Objects().Where(one => _document.GroupOf(one) != null).ToLookup(one => _document.GroupOf(one)!.Value);
            var all = new List<Entity> { entity };
            for (var i = 0; i < all.Count; i++)
            {
                all.AddRange(_membersOf[all[i]].Except(all));
            }

            all.RemoveAll(one => _bodyOf.GetValueOrDefault(one) != body);
            foreach (var one in body == 0 ? all : [])
            {
                SignObject(one, 0); // What stands still is not in the machine otherwise.
            }

            return Outline.Of(Outlines.BlocksOf(_document, all), joint.Pose.Position, u, v);
        }
    }

    private void SignObject(Entity entity, int body)
    {
        var id = _document.IdOf(entity);
        _signature.Add((id, (body, _document.PoseOf(entity))));
        Sign<SolidShape>(id, entity);
        Sign<PrefabLink>(id, entity);
        Sign<Repeat>(id, entity);
    }

    // Itself, or a group that it is in.
    private bool IsMarked(Entity entity)
    {
        var seen = new HashSet<Entity>();
        for (Entity? current = entity; current is { } item && seen.Add(item); current = _document.GroupOf(item))
        {
            if (_document.Registry.Has<Loose>(item))
            {
                return true;
            }
        }

        return false;
    }

    private void CollectObjects(Link[] links, Dictionary<Entity, int> movers)
    {
        var objects = links.Select(_ => new List<Entity>()).ToArray();
        foreach (var entity in _document.Objects())
        {
            var index = Body(entity, 0);
            if (index > 0 && _document.KindOf(entity) is not (LevelObjectKind.Group or LevelObjectKind.Layer or LevelObjectKind.Joint))
            {
                objects[index].Add(entity);
                SignObject(entity, index);
            }
        }

        for (var i = 1; i < links.Length; i++)
        {
            _objectsOf.Add(links[i], objects[i]);
        }

        return;

        int Body(Entity entity, int depth)
        {
            if (_bodyOf.TryGetValue(entity, out var known))
            {
                return known;
            }

            var index = movers.TryGetValue(entity, out var own) ? own : _document.Registry.Has<Loose>(entity) ? 0 : depth < 64 && _document.GroupOf(entity) is { } group ? Body(group, depth + 1) : 0;
            _bodyOf[entity] = index;
            return index;
        }
    }

    private void CollectParts(Link[] links, Dictionary<Entity, int> movers)
    {
        foreach (var (entity, index) in movers.OrderBy(pair => pair.Value))
        {
            var number = Mechanisms.FindIndex(mechanism => mechanism.Links.Contains(links[index]));
            Parts.Add((new MovingPart(_document.IdOf(entity), _objectsOf[links[index]]) { Machine = number, IsFree = Mechanisms[number].Base != null, Carries = links[index].Base != null }, links[index], Mechanisms[number]));
            // Only what is said about it changes how a machine moves. So that is a different machine, and a motor with another limit is not.
            if (IsMarked(entity))
            {
                _signature.Add((_document.IdOf(entity), typeof(Loose)));
                Weighed.Add(Parts[^1].Mechanism);
            }
        }

        foreach (var joint in Joints.Where(joint => joint is { Mechanism: not null } && MakesHeavy(joint)))
        {
            Weighed.Add(joint.Mechanism!);
        }
    }

    /// <summary>The mass of each link of a mechanism, where it is at rest.</summary>
    public Mass[] MassesOf(Mechanism mechanism)
    {
        if (!_masses.TryGetValue(mechanism, out var masses))
        {
            // Something without an inside still moves, so it needs a little.
            _masses.Add(mechanism, masses = [.. mechanism.Links.Select(link => mechanism.Base?.Between.Contains(link) == true ? Mass.None : WeightOf(link) is { Kilograms: > 0 } mass ? mass : new Mass(1e-3, link.Way?.Joint.Point ?? default, new Inertia(1e-6, 1e-6, 1e-6)))]);
        }

        return masses;
    }

    /// <summary>The mass of all that moves with a link.</summary>
    public Mass WeightOf(Link link)
    {
        return _matter == null ? Mass.None : _objectsOf[link].SelectMany(entity => _matter.PiecesOf(_document, entity)).Aggregate(Mass.None, (sum, piece) => sum + _matter.MassOf(piece));
    }

    /// <summary>The air of the level, or null when it has none, or nobody who knows about air is there.</summary>
    public Air? Air { get; set; }

    /// <summary>What the air sees of a mechanism, or null when there is none.</summary>
    public LinkAir? AirAround(Mechanism mechanism)
    {
        if (Air == null || _airflow == null || _matter == null)
        {
            return null;
        }

        return new LinkAir(() => ShapesOf(mechanism, _airflow, _matter));
    }

    private IAirShape?[] ShapesOf(Mechanism mechanism, IAirflow airflow, IMatter matter)
    {
        var links = mechanism.Links;
        var shapes = new IAirShape?[links.Length];
        for (var i = 0; i < links.Length; i++)
        {
            // What is fixed to something else is one shape with it: together two halves are one wide wing.
            if (mechanism.Base?.Between.Contains(links[i]) == true || Array.FindIndex(links, link => link.Path.AsSpan().SequenceEqual(links[i].Path)) != i)
            {
                continue;
            }

            var shape = airflow.ShapeOf([.. links.Where(link => link.Path.AsSpan().SequenceEqual(links[i].Path) && _objectsOf.ContainsKey(link)).SelectMany(link => _objectsOf[link]).SelectMany(entity => matter.PiecesOf(_document, entity))]);
            shapes[i] = shape.Places > 0 ? shape : null;
        }

        return shapes;
    }

    private void Problem(string code, string message, LocalText inShort, LocalText reason, params PlannedJoint[] joints)
    {
        Problems.Add(new MachineProblem(code, message, [.. joints.Select(joint => joint.Id)]) { Part = joints is [var first, ..] ? first.Joint.Part : StableId.None, Short = inShort, Reason = reason });
    }

    public static string List(IEnumerable<string> names)
    {
        const int most = 8;
        var all = names.ToList();
        return all.Count switch
        {
            0 => "nothing",
            1 => all[0],
            <= most => $"{string.Join(", ", all.Take(all.Count - 1))} and {all[^1]}",
            _ => $"{string.Join(", ", all.Take(most))} and {all.Count - most} more"
        };
    }
}
