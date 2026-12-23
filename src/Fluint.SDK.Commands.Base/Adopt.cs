//
// Adopt.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// No access level is declared, so this command is Dangerous: the default for anything nobody classified.
[Command("adopt", "Starts a Fluint instance from the console. Not implemented yet.")]
public class Adopt : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        return CommandResult.Error("'adopt' is not implemented yet.");
    }
}
