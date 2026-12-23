//
// Exit.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

[Module("Exit Command", "Exits the application with code 0", "enter this command to exit the application")]
public class Exit : ICommand
{
    public string Command => "exit";

    public CommandResult Run(string[] args)
    {
        Environment.Exit(0);

        return CommandResult.Success;
    }
}