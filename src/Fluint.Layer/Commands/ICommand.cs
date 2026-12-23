//
// ICommand.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

[Initialization(InitializationMethod.Instanced)]
public interface ICommand : IModule
{
    string Command
    {
        get;
    }

    CommandResult Run(string[] args);
}