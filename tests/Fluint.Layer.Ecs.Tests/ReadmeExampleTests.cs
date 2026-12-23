using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

/// <summary>The example of <c>src/Fluint.Layer/Ecs/README.md</c>, so that the documentation cannot go stale.</summary>
public class ReadmeExampleTests
{
    [Component("demo.position")]
    public record struct Position(float X, float Y);

    [Component("demo.velocity")]
    public record struct Velocity(float X, float Y);

    [Component("demo.hidden")]
    public record struct Hidden;

    public record struct GpuBuffer(object Handle);

    [Fact]
    public void Example()
    {
        var world = new Registry();
        using var recorder = new ChangeRecorder(world);

        var ball = world.Create();
        world.Add(ball, new Position(0, 0));
        world.Add(ball, new Velocity(1, 2));
        world.Add(ball, new GpuBuffer(new object()));

        var gizmo = world.CreateLocal();
        world.Add(gizmo, new Position(5, 5));

        foreach (var row in world.View<Position, Velocity>().Exclude<Hidden>())
        {
            row.Item1.X += row.Item2.X;
            row.Item1.Y += row.Item2.Y;
        }

        Assert.Equal(new Position(1, 2), world.Get<Position>(ball));
        Assert.Equal(new Position(5, 5), world.Get<Position>(gizmo)); // no Velocity: not in the view

        world.Get<Position>(ball).X = 10;
        world.Set(ball, new Position(10, 0));
        world.Patch<Position>(ball, (ref Position p) => p.Y += 1);

        var reactions = 0;
        world.Pool<Position>().Changed += (Entity e, in Position before, in Position after) => reactions++;

        var other = new Registry();
        foreach (var change in recorder.Changes)
        {
            other.Apply(change);
        }

        Assert.Equal(1, other.EntityCount);
        Assert.True(other.TryGetEntity(world.GetStableId(ball), out var ballThere));
        Assert.Equal(new Position(10, 1), other.Get<Position>(ballThere));
        Assert.Equal(new Velocity(1, 2), other.Get<Velocity>(ballThere));
        Assert.False(other.Has<GpuBuffer>(ballThere));

        world.Apply(recorder.Changes[^1].Invert());

        Assert.Equal(new Position(10, 0), world.Get<Position>(ball));
        Assert.Equal(1, reactions);
    }
}
