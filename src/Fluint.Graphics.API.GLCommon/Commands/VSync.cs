//
// VSync.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.UI;

namespace Fluint.Graphics.API.GLCommon.Commands;

[Command("vsync", "Turns vertical sync of the main window on or off. Without an argument it toggles.",
    Access = CommandAccess.Write)]
public class VSync : Command<VSync.Arguments>
{
    private readonly ModulePacket _packet;

    public VSync(ModulePacket packet, ILogger logger)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var window = _packet.GetSingleton<IGuiInstanceManager>().Windows.FirstOrDefault();
        if (window is null)
        {
            return CommandResult.Error("Couldn't find window object");
        }

        window.VSync = arguments.Enabled ?? !window.VSync;

        return CommandResult.Ok(new { vsync = window.VSync }, window.VSync
            ? "VSync is ON"
            : "VSync is OFF");
    }

    public sealed class Arguments
    {
        // 'bool?' can be "not given", which a plain bool cannot: that is how the command knows to toggle.
        [Parameter("true (or 'on') or false (or 'off'). Left out: switch to the other state.")]
        public bool? Enabled
        {
            get;
            init;
        }
    }
}
