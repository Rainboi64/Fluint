// 
// CommandResult.cs
// 
// Copyright (C) 2021 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

public class CommandResult
{
    public readonly object Data;
    public readonly CommandStatus Status = CommandStatus.Success;

    public CommandResult(object data, CommandStatus status)
    {
        Data = data;
        Status = status;
    }

    public CommandResult(CommandStatus status)
    {
        Status = status;
    }


    public CommandResult(object data)
    {
        Data = data;
    }

    public static CommandResult Success => new(CommandStatus.Success);
    public static CommandResult Failure => new(CommandStatus.Failure);
    public static CommandResult Unknown => new(CommandStatus.Unknown);

    public static CommandResult Error(string message)
    {
        return new CommandResult(message, CommandStatus.Failure);
    }

    public override string ToString()
    {
        return $"[{Status}] : [{Data}]";
    }
}