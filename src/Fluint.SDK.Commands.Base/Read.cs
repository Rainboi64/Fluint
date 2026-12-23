//
// Read.cs
//
// Copyright (C) 2022 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.SDK.Commands.Base;

// Reads a file into a file system of its own; touches no editor state.
[Command("read", "Loads a virtual file system from a file and shows its contents.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Read : Command<Read.Arguments>
{
    private readonly ModulePacket _packet;

    public Read(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var vfs = _packet.CreateScoped<IVirtualFileSystem>();
        vfs.LoadFromFile(arguments.Path);

        var listing = vfs.Root.ToString();
        return CommandResult.Ok(listing, listing);
    }

    public sealed class Arguments
    {
        [Parameter("The file to read.", FilePath = true)]
        public required string Path
        {
            get;
            init;
        }
    }
}
