//
// Sleep.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Threading;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// Sleeping on the main thread would freeze the window. Dangerous because it blocks its caller for as long
// as the caller asks.
[Command("sleep", "Waits for a number of milliseconds.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Sleep : Command<Sleep.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        Thread.Sleep(arguments.Milliseconds);
        return CommandResult.Success;
    }

    public sealed class Arguments
    {
        [Parameter("How long to wait, in milliseconds.", Minimum = 0)]
        public required int Milliseconds
        {
            get;
            init;
        }
    }
}
