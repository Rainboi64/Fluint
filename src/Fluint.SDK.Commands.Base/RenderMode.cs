using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;

namespace Fluint.SDK.Commands.Base;

/// <summary>The one parameter of the two render switches below.</summary>
public sealed class RenderSwitchArguments
{
    [Parameter("true (or 'on') to draw them, false (or 'off') to hide them.")]
    public required bool Enabled
    {
        get;
        init;
    }
}

[Command("render-surfaces", "Turns the drawing of mesh surfaces on or off.", Access = CommandAccess.Write)]
public class RenderSurfacesCommand : Command<RenderSwitchArguments>
{
    private readonly IGeometrySystem _system;

    public RenderSurfacesCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public override CommandResult Run(RenderSwitchArguments arguments)
    {
        _system.RenderSurfaces = arguments.Enabled;

        return CommandResult.Ok(new { render_surfaces = _system.RenderSurfaces },
            $"Render surfaces: {(_system.RenderSurfaces ? "on" : "off")}");
    }
}

[Command("render-wireframe", "Turns the drawing of mesh edges (wireframe) on or off.", Access = CommandAccess.Write)]
public class RenderWireframeCommand : Command<RenderSwitchArguments>
{
    private readonly IGeometrySystem _system;

    public RenderWireframeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public override CommandResult Run(RenderSwitchArguments arguments)
    {
        _system.RenderWireframe = arguments.Enabled;

        return CommandResult.Ok(new { render_wireframe = _system.RenderWireframe },
            $"Render wireframe: {(_system.RenderWireframe ? "on" : "off")}");
    }
}
