// 
// Echo.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

public class Echo : ICommand
{
    public string Command => "echo";

    public CommandResult Run(string[] args)
    {
        foreach (var item in args)
        {
            Console.WriteLine(item);
        }

        return CommandResult.Success;
        ;
    }
}