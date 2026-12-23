// 
// ICommandVariables.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System.Collections.Generic;

namespace Fluint.Layer.Commands;

[Initialization(InitializationMethod.Singleton)]
public interface ICommandVariables : IModule
{
    void Add(string name, object value);
    object Get(string name);
    IReadOnlyDictionary<string, object> AsDictionary();
}