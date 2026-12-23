//
// Exit.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Threading;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Runtime;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

[Module("Adopt Command", "Starts a fluint instance from an SDK", "enter this command to start the application")]
public class Adopt : ICommand
{
    private readonly ModulePacket _packet;

    public Adopt(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "adopt";

    public CommandResult Run(string[] args)
    {
        
        return new CommandResult("1");
    }
}