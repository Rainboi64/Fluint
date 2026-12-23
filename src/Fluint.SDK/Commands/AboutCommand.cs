//
// About.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Reflection;
using Fluint.Layer;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands;

[Module("About Command", "Returns info about the loaded assembly.",
    "Returns info about the loaded assembly, doesn't support arguments")]
public class About : ICommand
{
    public string Command => "about";

    public CommandResult Run(string[] args)
    {
        return new CommandResult($"Working Assembly: {Assembly.GetExecutingAssembly().GetName()}");
    }
}