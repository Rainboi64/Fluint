//
// Clear.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

[Command("clear", "Clears the console window.", Access = CommandAccess.Write)]
public class Clear : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        Console.Clear();
        return CommandResult.Success;
    }
}
