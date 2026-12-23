using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Commands;
using Fluint.Graphics.RayTracer.Objects;

namespace Fluint.Graphics.RayTracer.Integration;

[Module("Black Hole", "Add or remove a black hole from the active ray tracer scene",
    "blackhole add [x y z [rs]]  |  blackhole clear")]
public class BlackHoleCommand : ICommand
{
    private readonly ModulePacket _packet;

    public BlackHoleCommand(ModulePacket packet) => _packet = packet;

    public string Command => "blackhole";

    // Runs on the main thread like every command, the same thread that copies the scene for the tracer, so
    // changing the list below cannot collide with a copy in progress.
    public CommandResult Run(string[] args)
    {
        var world = _packet.GetInstances<RayTracerJob>().FirstOrDefault()?.ActiveWorld;
        if (world is null)
            return CommandResult.Error("No active ray tracer scene — run 'raytracer open' first.");

        if (args.Length == 0)
            return CommandResult.Error("usage: blackhole add [x y z [rs]]  |  blackhole clear");

        switch (args[0])
        {
            case "clear":
                world.BlackHoles.Clear();
                world.Rebuild();
                return new CommandResult("Black hole removed.", CommandStatus.Success);

            case "add":
            {
                var p = new BlackHoleParams
                {
                    Position            = new Vector3(0f, 0f, 0f),
                    SchwarzschildRadius = 1.0f,
                    DiskInnerRadius     = 2.0f,
                    DiskOuterRadius     = 6.0f,
                    DiskBrightness      = 3.0f,
                    DiskAngularVelocity = 0.3f,
                    InfluenceRadius     = 20.0f
                };

                if (args.Length >= 4 &&
                    float.TryParse(args[1], out float x) &&
                    float.TryParse(args[2], out float y) &&
                    float.TryParse(args[3], out float z))
                {
                    p.Position = new Vector3(x, y, z);
                }

                if (args.Length >= 5 && float.TryParse(args[4], out float rs))
                {
                    p.SchwarzschildRadius = rs;
                    p.InfluenceRadius     = rs * 20f;
                }

                if (world.BlackHoles.Count == 0)
                    world.BlackHoles.Add(p);
                else
                    world.BlackHoles[0] = p;

                world.Rebuild();

                return new CommandResult(
                    $"Black hole added at ({p.Position.X:F1}, {p.Position.Y:F1}, {p.Position.Z:F1}), rs={p.SchwarzschildRadius:F2}.",
                    CommandStatus.Success);
            }

            default:
                return CommandResult.Error($"Unknown subcommand '{args[0]}'. Use: blackhole add | blackhole clear");
        }
    }
}
