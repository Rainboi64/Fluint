//
// JointFinderTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>What one click finds out, compared with machines that somebody has built with care.</summary>
/// <remarks>The rings of the springs are asked about twice. Whoever gives a ring a motor gets a hinge, but in the sample they hang on springs, and that is what the 14 others are. The rocker over the cams turns where it touches its bracket, 3 cm beside the place in the sample.</remarks>
public sealed class JointFinderTests(ITestOutputHelper output)
{
    private sealed record Known(string Name, Joint Joint, Double3 At, Double3 Axis);

    [Theory]
    [InlineData("engine.json", 2)]
    [InlineData("springs-and-flywheel.json", 14)]
    [InlineData("two-winches.json", 0)]
    [InlineData("cam-shaft.json", 4)]
    public void AnswersAreThoseOfTheSamples(string sample, int others)
    {
        using var host = new MachineHost();
        host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", sample)));
        var level = host.Level;
        var joints = level.Objects().Where(entity => level.Registry.TryGet<Joint>(entity, out var joint) && joint.Kind is JointKind.Hinge or JointKind.Slider)
            .Select(entity => new Known(level.NameOf(entity), level.Registry.Get<Joint>(entity), level.PoseOf(entity).Position, level.PoseOf(entity).DirectionToWorld(new Double3(0, 1, 0)))).ToList();
        host.Do("[" + string.Join(", ", level.Objects().Where(level.Registry.Has<Joint>).Select(entity => $$"""{"op": "delete", "objects": ["{{level.NameOf(entity)}}"]}""")) + "]");
        var finder = host.Packet.GetSingleton<IJointFinder>();
        var (watch, slowest, asked) = (new System.Diagnostics.Stopwatch(), TimeSpan.Zero, 0);
        var (same, still, different) = (0, 0, 0);
        foreach (var part in joints.GroupBy(joint => joint.Joint.Part))
        {
            Assert.True(level.Registry.TryGetEntity(part.Key, out var whole));
            var blocks = level.AllMembersOf(whole).Prepend(whole).Where(one => level.PiecesOf(one).Any()).ToList();
            foreach (var kind in new[] { (JointKind?)null, part.First().Joint.Kind })
            {
                foreach (var block in blocks)
                {
                    watch.Restart();
                    var found = finder.Find(level, new JointQuestion(block) { Kind = kind });
                    if (watch.ElapsedMilliseconds > 40)
                    {
                        output.WriteLine($"slow {level.NameOf(block)} {kind}: {watch.ElapsedMilliseconds} ms");
                    }

                    slowest = watch.Elapsed > slowest && asked++ > 0 ? watch.Elapsed : slowest;
                    var truth = part.FirstOrDefault(joint => IsSame(joint, found) && found!.On == On(joint));
                    var near = truth ?? part.FirstOrDefault(joint => IsSame(joint, found));
                    var (word, what) = truth != null ? ("same", same++) : near != null && part.Count() == 1 && IsStill(near) && found!.On is var on && (on == null || !joints.Exists(joint => joint.Joint.Part == level.IdOf(on.Value))) ? ("still", still++) : ("OTHER", different++);
                    if (truth == null)
                    {
                        output.WriteLine($"{word} {level.NameOf(block)} in {level.NameOf(whole)}, asked for {kind?.ToString() ?? "a motor"}: {Tell(found)} — was {string.Join(" / ", part.Select(joint => $"{joint.Joint.Kind} on {Name(On(joint))} along {Short(joint.Axis)}"))}");
                    }
                }
            }
        }

        output.WriteLine($"{sample}: {same} the same, {still} the same movement on something else that stands still, {different} other; the slowest took {slowest.TotalMilliseconds:0.0} ms");
        Assert.Equal(others, different);

        Entity? On(Known joint)
        {
            return !joint.Joint.On.IsNone && level.Registry.TryGetEntity(joint.Joint.On, out var on) ? on : null;
        }

        bool IsStill(Known joint)
        {
            return !joints.Exists(other => other.Joint.Part == joint.Joint.On);
        }

        bool IsSame(Known joint, JointGuess? found)
        {
            return found != null && level.IdOf(found.Part) == joint.Joint.Part && found.Kind == joint.Joint.Kind && Double3.Cross(found.Axis, joint.Axis).Length < 1e-3
                   && (joint.Joint.Kind == JointKind.Slider || Double3.Cross(found.At - joint.At, joint.Axis).Length < 2e-3);
        }

        static string Short(Double3 one)
        {
            return FormattableString.Invariant($"[{one.X:0.##}, {one.Y:0.##}, {one.Z:0.##}]");
        }

        string Name(Entity? entity)
        {
            return entity is { } one ? level.NameOf(one) : "the level";
        }

        string Tell(JointGuess? found)
        {
            return found == null ? "nothing" : $"{level.NameOf(found.Part)} {found.Kind} on {Name(found.On)} along {Short(found.Axis)} at {Short(found.At)}{(found.IsSure ? "" : ", not sure")}";
        }
    }
}
