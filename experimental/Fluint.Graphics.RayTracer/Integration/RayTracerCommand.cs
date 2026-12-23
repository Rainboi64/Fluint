using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;

namespace Fluint.Graphics.RayTracer.Integration;

[Module("Ray Tracer", "Open or close the ray tracer panel",
    "raytracer open  |  raytracer close  |  raytracer status")]
public class RayTracerCommand : ICommand
{
    private readonly ModulePacket _packet;

    public RayTracerCommand(ModulePacket packet) => _packet = packet;

    public string Command => "raytracer";

    public CommandResult Run(string[] args)
    {
        var job = _packet.GetInstances<RayTracerJob>().FirstOrDefault();
        if (job is null)
            return CommandResult.Error("The ray tracer job is not loaded.");

        switch (args.Length > 0 ? args[0].ToLower() : "status")
        {
            case "open":
                return job.Open()
                    ? new CommandResult("Ray tracer panel opened.", CommandStatus.Success)
                    : CommandResult.Error("There is no window to open the panel in.");

            case "close":
                job.Close();
                return new CommandResult("Ray tracer panel closed.", CommandStatus.Success);

            case "status":
                return new CommandResult(job.IsOpen ? "Ray tracer panel is open." : "Ray tracer panel is closed.",
                    CommandStatus.Success);

            default:
                return CommandResult.Error($"Unknown subcommand '{args[0]}'. Use: raytracer open | close | status");
        }
    }
}
