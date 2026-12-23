//
// Contracts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer;

namespace Fluint.Modularity.Tests;

// The interfaces the modules compiled by these tests implement. They play the role Fluint.Layer has in the real
// program: they are loaded once and shared by every version of a module.

[Initialization(InitializationMethod.Singleton)]
public interface IGreeter : IModule
{
    string Greet(string name);

    int Calls
    {
        get;
        set;
    }

    event EventHandler<string> Greeted;

    T Echo<T>(T value);

    bool TryParse(string text, out int value);
}

/// <summary>A singleton that depends on <see cref="IGreeter" />, implemented here, so it is never replaced.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IReception : IModule
{
    IGreeter Greeter
    {
        get;
    }
}

public sealed class Reception(IGreeter greeter) : IReception
{
    public IGreeter Greeter
    {
        get;
    } = greeter;
}

[Initialization(InitializationMethod.Scoped)]
public interface IPart : IModule
{
    string Name
    {
        get;
    }
}

[Initialization(InitializationMethod.Instanced)]
public interface ITool : IModule
{
    string Name
    {
        get;
    }
}

/// <summary>Where compiled modules write down what happened to them. Static, so it survives their DLL.</summary>
public static class Journal
{
    private static readonly List<string> Lines = [];

    public static void Add(string line)
    {
        lock (Lines)
        {
            Lines.Add(line);
        }
    }

    public static string[] Take()
    {
        lock (Lines)
        {
            var lines = Lines.ToArray();
            Lines.Clear();
            return lines;
        }
    }
}
