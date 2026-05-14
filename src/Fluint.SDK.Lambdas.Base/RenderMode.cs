using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

[Module("Render Surfaces", "Toggle surface rendering on or off",
    "render-surfaces <on|off>")]
public class RenderSurfacesCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public RenderSurfacesCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "render-surfaces";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: render-surfaces <on|off>");

        var val = args[0].ToLower();
        if      (val is "on"  or "true"  or "1") _system.RenderSurfaces = true;
        else if (val is "off" or "false" or "0") _system.RenderSurfaces = false;
        else return LambdaObject.Error($"unknown value '{args[0]}' — use on or off");

        return new LambdaObject($"Render surfaces: {(_system.RenderSurfaces ? "on" : "off")}", LambdaStatus.Success);
    }
}

[Module("Render Wireframe", "Toggle wireframe rendering on or off",
    "render-wireframe <on|off>")]
public class RenderWireframeCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public RenderWireframeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "render-wireframe";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: render-wireframe <on|off>");

        var val = args[0].ToLower();
        if      (val is "on"  or "true"  or "1") _system.RenderWireframe = true;
        else if (val is "off" or "false" or "0") _system.RenderWireframe = false;
        else return LambdaObject.Error($"unknown value '{args[0]}' — use on or off");

        return new LambdaObject($"Render wireframe: {(_system.RenderWireframe ? "on" : "off")}", LambdaStatus.Success);
    }
}
