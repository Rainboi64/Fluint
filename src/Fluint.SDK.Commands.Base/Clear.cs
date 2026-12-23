//
// Clear.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

[Module("Clear Command", "Clears the sdk text", "enter the command to clean console window.")]
public class Clear : ICommand
{
    public string Command => "clear";

    public CommandResult Run(string[] args)
    {
        Console.Clear();
        return CommandResult.Success;
    }
}