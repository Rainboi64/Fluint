// 
// Read.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.SDK.Commands.Base;

// Reads a file into a file system of its own; touches no editor state.
[CommandThread(CommandThread.Caller)]
public class Read : ICommand
{
    private readonly ModulePacket _packet;

    public Read(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "read";

    public CommandResult Run(string[] args)
    {
        var vfs = _packet.CreateScoped<IVirtualFileSystem>();
        vfs.LoadFromFile(args[0]);
        Console.WriteLine(vfs.Root.ToString());
        return new CommandResult(CommandStatus.Success);
    }
}