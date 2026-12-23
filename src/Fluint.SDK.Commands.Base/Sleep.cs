// 
// Sleep.cs
// 
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Threading;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// Sleeping on the main thread would freeze the window.
[CommandThread(CommandThread.Caller)]
public class Sleep : ICommand
{
    public string Command => "sleep";

    public CommandResult Run(string[] args)
    {
        var length = args.Length;
        if (length != 1)
        {
            return CommandResult.Error(
                "Invalid argument count, please supply the amount of milliseconds the thread will sleep for in the following format 'sleep {milliseconds}'.");
        }

        if (!int.TryParse(args[0], out var duration))
        {
            return CommandResult.Error(
                "Invalid argument count, please supply the amount of milliseconds the thread will sleep for in the following format 'sleep {milliseconds}'.");
        }

        Thread.Sleep(duration);
        return CommandResult.Success;
    }
}