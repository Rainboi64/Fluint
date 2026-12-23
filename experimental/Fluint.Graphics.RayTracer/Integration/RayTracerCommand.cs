using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.Graphics.RayTracer.Integration;

[Command("raytracer", "Opens or closes the ray tracer panel, or says whether it is open.",
    Access = CommandAccess.Write)]
public class RayTracerCommand : Command<RayTracerCommand.Arguments>
{
    public enum Action
    {
        Open,
        Close,
        Status
    }

    private readonly ModulePacket _packet;

    public RayTracerCommand(ModulePacket packet) => _packet = packet;

    public override CommandResult Run(Arguments arguments)
    {
        var job = _packet.GetInstances<RayTracerJob>().FirstOrDefault();
        if (job is null)
            return CommandResult.Error("The ray tracer job is not loaded.");

        switch (arguments.Action)
        {
            case Action.Open:
                return job.Open()
                    ? CommandResult.Ok(new { open = true }, "Ray tracer panel opened.")
                    : CommandResult.Error("There is no window to open the panel in.");

            case Action.Close:
                job.Close();
                return CommandResult.Ok(new { open = false }, "Ray tracer panel closed.");

            default:
                return CommandResult.Ok(new { open = job.IsOpen },
                    job.IsOpen ? "Ray tracer panel is open." : "Ray tracer panel is closed.");
        }
    }

    public sealed class Arguments
    {
        [Parameter("What to do with the panel.")]
        public Action Action { get; init; } = Action.Status;
    }
}
