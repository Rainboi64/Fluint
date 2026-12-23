//
// ICommandRunner.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

[Initialization(InitializationMethod.Scoped)]
public interface ICommandRunner : IModule
{
    void Add(ICommand command);
    CommandResult Parse(string command, string[] args);
}