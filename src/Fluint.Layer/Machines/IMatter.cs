//
// IMatter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;

namespace Fluint.Layer.Machines;

/// <summary>
///     What the things in a level are made of and how heavy that makes them. The one place where this is calculated, for what joints move and for what is loose
///     alike.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface IMatter : IModule
{
    /// <summary>The pieces of an object that can be touched and have a weight. None for what is hidden, for points and for triggers, which one walks through.</summary>
    IReadOnlyList<LevelPiece> PiecesOf(LevelDocument document, Entity entity);

    /// <summary>Whether a piece can be touched and has a weight. Hidden ones are up to whoever asks.</summary>
    bool IsThere(LevelPiece piece);

    /// <summary>What a piece is like. When it has several materials, that of the one that covers most of it.</summary>
    MaterialMatter Of(LevelPiece piece);

    /// <summary>What a material is like, for something that is no piece, such as a ground.</summary>
    MaterialMatter Of(string material);

    /// <summary>The mass of a piece, where it is in the level. <see cref="Mass.None" /> when it is open or as thin as nothing.</summary>
    Mass MassOf(LevelPiece piece);
}
