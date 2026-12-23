using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

[Module("Render Surfaces", "Toggle surface rendering on or off",
    "render-surfaces <on|off>")]
public class RenderSurfacesCommand : ICommand
{
    private readonly IGeometrySystem _system;

    public RenderSurfacesCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "render-surfaces";

    public CommandResult Run(string[] args)
    {
        if (args.Length < 1)
            return CommandResult.Error("usage: render-surfaces <on|off>");

        var val = args[0].ToLower();
        if      (val is "on"  or "true"  or "1") _system.RenderSurfaces = true;
        else if (val is "off" or "false" or "0") _system.RenderSurfaces = false;
        else return CommandResult.Error($"unknown value '{args[0]}' — use on or off");

        return new CommandResult($"Render surfaces: {(_system.RenderSurfaces ? "on" : "off")}", CommandStatus.Success);
    }
}

[Module("Render Wireframe", "Toggle wireframe rendering on or off",
    "render-wireframe <on|off>")]
public class RenderWireframeCommand : ICommand
{
    private readonly IGeometrySystem _system;

    public RenderWireframeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "render-wireframe";

    public CommandResult Run(string[] args)
    {
        if (args.Length < 1)
            return CommandResult.Error("usage: render-wireframe <on|off>");

        var val = args[0].ToLower();
        if      (val is "on"  or "true"  or "1") _system.RenderWireframe = true;
        else if (val is "off" or "false" or "0") _system.RenderWireframe = false;
        else return CommandResult.Error($"unknown value '{args[0]}' — use on or off");

        return new CommandResult($"Render wireframe: {(_system.RenderWireframe ? "on" : "off")}", CommandStatus.Success);
    }
}
