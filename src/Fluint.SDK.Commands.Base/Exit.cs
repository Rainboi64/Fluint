//
// Exit.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

[Command("exit", "Exits the application with code 0.", Access = CommandAccess.Dangerous)]
public class Exit : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        Environment.Exit(0);

        return CommandResult.Success;
    }
}
