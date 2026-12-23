using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.SDK;

namespace Fluint.Graphics.RayTracer.Integration;

[Module("Ray Tracer", "Open or close the ray tracer panel",
    "raytracer open  |  raytracer close  |  raytracer status")]
public class RayTracerLambda : ILambda
{
    private readonly ModulePacket _packet;

    public RayTracerLambda(ModulePacket packet) => _packet = packet;

    public string Command => "raytracer";

    public LambdaObject Run(string[] args)
    {
        var job = _packet.GetInstances<RayTracerJob>().FirstOrDefault();
        if (job is null)
            return LambdaObject.Error("The ray tracer job is not loaded.");

        switch (args.Length > 0 ? args[0].ToLower() : "status")
        {
            case "open":
                return job.Open()
                    ? new LambdaObject("Ray tracer panel opened.", LambdaStatus.Success)
                    : LambdaObject.Error("There is no window to open the panel in.");

            case "close":
                job.Close();
                return new LambdaObject("Ray tracer panel closed.", LambdaStatus.Success);

            case "status":
                return new LambdaObject(job.IsOpen ? "Ray tracer panel is open." : "Ray tracer panel is closed.",
                    LambdaStatus.Success);

            default:
                return LambdaObject.Error($"Unknown subcommand '{args[0]}'. Use: raytracer open | close | status");
        }
    }
}
