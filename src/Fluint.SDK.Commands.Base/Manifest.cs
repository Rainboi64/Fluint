// 
// Manifest.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

public class Manifest : ICommand
{
    private readonly ModulePacket _packet;

    public Manifest(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "manifest";

    public CommandResult Run(string[] args)
    {
        return new CommandResult(_packet.CurrentRuntime.ModuleManifest.ToString(), CommandStatus.Success);
    }
}