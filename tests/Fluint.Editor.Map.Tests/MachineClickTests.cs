//
// MachineClickTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>Machines that were built with care: their joints are taken out, and one click on each block should bring the same ones back.</summary>
/// <remarks>
///     The others have reasons. Who points at a crank pin or the pin of a planet gear means that pin, and not the bearing of the whole part. What hangs on
///     springs gets a hinge from the tool Motor. The rocker turns where it touches its bracket, which is 3 cm beside the place in the sample.
/// </remarks>
public sealed class MachineClickTests(ITestOutputHelper output)
{
    private sealed record Known(Joint Joint, Double3 At, Double3 Axis);

    [Theory]
    [InlineData("engine.json", "motor", 6)]
    [InlineData("engine.json", "", 4)]
    [InlineData("springs-and-flywheel.json", "motor", 14)]
    [InlineData("springs-and-flywheel.json", "", 0)]
    [InlineData("two-winches.json", "motor", 0)]
    [InlineData("two-winches.json", "", 0)]
    [InlineData("cam-shaft.json", "motor", 3)]
    [InlineData("cam-shaft.json", "", 3)]
    public void OneClickBringsTheJointBack(string sample, string tool, int others)
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        using var map = new MapDriver(host, [new SelectTool(), .. MachineToolTests.ToolsOf(host)]);
        map.Session.Grid = new LevelGrid(0.25f, false);
        map.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "machines", sample)));
        var (level, registry) = (map.Document, map.Document.Registry);
        var joints = level.Objects().Where(entity => registry.TryGet<Joint>(entity, out var joint) && joint.Kind is JointKind.Hinge or JointKind.Slider).Select(Read).ToList();
        map.Do("[" + string.Join(", ", level.Objects().Where(registry.Has<Joint>).Select(entity => $$"""{"op": "delete", "objects": ["{{level.IdOf(entity)}}"]}""")) + "]");
        var (same, still, asked, different, hidden) = (0, 0, 0, 0, 0);
        foreach (var part in joints.GroupBy(joint => joint.Joint.Part))
        {
            Assert.True(registry.TryGetEntity(part.Key, out var whole));
            map.Map.State.Tool = "select";
            map.Session.Selection = LevelSelection.Of(part.Key);
            map.Frame(2);
            map.Press(Key.F);
            map.Frame(90);
            foreach (var block in level.AllMembersOf(whole).Prepend(whole).Where(one => level.PiecesOf(one).Any()).ToList())
            {
                map.Map.State.Tool = tool.Length > 0 ? tool : part.First().Joint.Kind == JointKind.Hinge ? "hinge" : "slider";
                map.Session.Selection = LevelSelection.Empty;
                if (!PointAt(level.IdOf(block)))
                {
                    hidden++; // Something else is in front of it in every view.
                    continue;
                }

                var steps = map.Session.History.Undo.Count;
                map.Input.Press(MouseButton.Left);
                map.Frame();
                map.Input.Release(MouseButton.Left);
                map.Frame();
                if (map.Session.History.Undo.Count == steps)
                {
                    asked++;
                    output.WriteLine($"asks {level.NameOf(block)}: {map.Map.Hint}");
                    map.Press(Key.Escape);
                    continue;
                }

                var made = Read(level.Objects().Single(registry.Has<Joint>));
                var near = part.FirstOrDefault(joint => IsSame(joint, made));
                if (near != null && near.Joint.On == made.Joint.On)
                {
                    same++;
                }
                else if (near != null && part.Count() == 1 && IsStill(near.Joint.On) && IsStill(made.Joint.On))
                {
                    still++;
                }
                else
                {
                    different++;
                    output.WriteLine($"OTHER {level.NameOf(block)}: {Tell(made)}, was {string.Join(" / ", part.Select(Tell))}");
                }

                Assert.True(map.Host.Editor.Undo(map.Session).Ok);
                map.Frame();
            }
        }

        output.WriteLine($"{sample} {tool}: {same} the same, {still} the same on something else that stands still, {asked} asked, {different} other, {hidden} hidden");
        Assert.Equal(others, different);

        Known Read(Entity entity)
        {
            var pose = level.PoseOf(entity);
            return new Known(registry.Get<Joint>(entity), pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized());
        }

        bool IsStill(StableId id)
        {
            return !joints.Exists(other => other.Joint.Part == id);
        }

        static bool IsSame(Known joint, Known made)
        {
            return made.Joint.Part == joint.Joint.Part && made.Joint.Kind == joint.Joint.Kind && Double3.Cross(made.Axis, joint.Axis).Length < 1e-3
                   && (joint.Joint.Kind == JointKind.Slider || Double3.Cross(made.At - joint.At, joint.Axis).Length < 2e-3);
        }

        string Tell(Known joint)
        {
            return $"{Name(joint.Joint.Part)} {joint.Joint.Kind} on {Name(joint.Joint.On)} along {joint.Axis.ToVector3()}";
        }

        string Name(StableId id)
        {
            return registry.TryGetEntity(id, out var entity) ? level.NameOf(entity) : "the level";
        }

        // The first place, in the middle of the block if possible, where somebody sees it.
        bool PointAt(StableId id)
        {
            Assert.True(registry.TryGetEntity(id, out var entity));
            var box = level.BoundsOf(entity)!.Value;
            foreach (var view in new[] { LevelView.Perspective, LevelView.Front, LevelView.Top, LevelView.Left })
            {
                foreach (var (x, y, z) in from x in Steps from y in Steps from z in Steps orderby Math.Abs(x) + Math.Abs(y) + Math.Abs(z) select (x, y, z))
                {
                    var at = map.On(view, box.Center + box.Size * new Layer.Mathematics.Vector3(x, y, z));
                    if (!map.Map.State.Panes[map.Of(view)].Contains(at))
                    {
                        continue;
                    }

                    map.Input.MouseLocation = at;
                    if (map.Map.State.ActiveView != map.Of(view))
                    {
                        map.Frame();
                    }

                    if (map.Map.PickSurface(at - map.Map.State.Panes[map.Of(view)].Position).Id == id)
                    {
                        map.Frame(2);
                        return true;
                    }
                }
            }

            return false;
        }
    }

    private static readonly float[] Steps = [0, 0.3f, -0.3f, 0.45f, -0.45f];
}
