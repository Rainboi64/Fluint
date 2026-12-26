//
// IFirstBuild.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Levels;

/// <summary>Something small that a new person builds step by step, to learn how it goes. The start screen offers it in one line at the bottom, and nobody has to take it.</summary>
/// <remarks>As long as no module brings one, there is no such line.</remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IFirstBuild : IModule
{
    /// <summary>What is built, as something to do: "Build a cart that drives".</summary>
    string Title
    {
        get;
    }

    /// <summary>A few words about it: "five small steps, leave whenever you like".</summary>
    string Note
    {
        get;
    }

    /// <summary>The person wants it. The start screen has closed, and an empty level is open.</summary>
    void Begin();
}
