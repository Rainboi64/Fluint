//
// IShowingSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Showings;

/// <summary>Brings answers to questions about using a part of Fluint. Every class that implements this is found by the module scan, and comes and goes with its module.</summary>
[Initialization(InitializationMethod.Instanced)]
public interface IShowingSource : IModule
{
    /// <summary>All of them, in the language of the person.</summary>
    IReadOnlyList<Showing> Showings
    {
        get;
    }
}
