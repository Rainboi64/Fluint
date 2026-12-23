using System.Globalization;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Objects;

namespace Fluint.Graphics.RayTracer.Integration;

[Command("blackhole", "Adds a black hole to the active ray tracer scene (or replaces the one there), or removes it.",
    Access = CommandAccess.Write)]
public class BlackHoleCommand : Command<BlackHoleCommand.Arguments>
{
    public enum Action
    {
        Add,
        Clear
    }

    private readonly ModulePacket _packet;

    public BlackHoleCommand(ModulePacket packet) => _packet = packet;

    // Runs on the main thread like every command, the same thread that copies the scene for the tracer, so
    // changing the list below cannot collide with a copy in progress.
    public override CommandResult Run(Arguments arguments)
    {
        var world = _packet.GetInstances<RayTracerJob>().FirstOrDefault()?.ActiveWorld;
        if (world is null)
            return CommandResult.Error("No active ray tracer scene — run 'raytracer open' first.");

        if (arguments.Action == Action.Clear)
        {
            world.BlackHoles.Clear();
            world.Rebuild();
            return CommandResult.Text("Black hole removed.");
        }

        var p = new BlackHoleParams
        {
            Position            = new Vector3(arguments.X, arguments.Y, arguments.Z),
            SchwarzschildRadius = arguments.Rs,
            DiskInnerRadius     = 2.0f,
            DiskOuterRadius     = 6.0f,
            DiskBrightness      = 3.0f,
            DiskAngularVelocity = 0.3f,
            InfluenceRadius     = arguments.Rs * 20f
        };

        if (world.BlackHoles.Count == 0)
            world.BlackHoles.Add(p);
        else
            world.BlackHoles[0] = p;

        world.Rebuild();

        return CommandResult.Ok(
            new { x = arguments.X, y = arguments.Y, z = arguments.Z, rs = arguments.Rs },
            string.Create(CultureInfo.InvariantCulture,
                $"Black hole added at ({p.Position.X:F1}, {p.Position.Y:F1}, {p.Position.Z:F1}), rs={p.SchwarzschildRadius:F2}."));
    }

    public sealed class Arguments
    {
        [Parameter("'add' places the black hole, 'clear' removes it.")]
        public required Action Action { get; init; }

        [Parameter("Position on the X axis.")]
        public float X { get; init; }

        [Parameter("Position on the Y axis.")]
        public float Y { get; init; }

        [Parameter("Position on the Z axis.")]
        public float Z { get; init; }

        [Parameter("Schwarzschild radius: the size of the event horizon.", Name = "rs", Minimum = 0)]
        public float Rs { get; init; } = 1.0f;
    }
}
