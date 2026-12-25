//
// IFileOpener.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.UI;

/// <summary>
///     Opens a kind of file of the project for work, for example a drawing in the panel for drawings. A double click in the Files
///     panel asks all of them. Levels and prefabs are opened by the editor itself.
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface IFileOpener : IModule
{
    /// <summary>Whether it is for this file. Decided by the name alone, because it is asked for every file that is shown.</summary>
    /// <param name="path">In the project, for example <c>scripts/life.script</c>.</param>
    bool CanOpen(string path);

    /// <param name="path">A file for which <see cref="CanOpen" /> is true.</param>
    /// <param name="by">Who opens it: "You" for the person.</param>
    /// <exception cref="Levels.LevelEditException">It cannot be opened. The message says why.</exception>
    void Open(string path, string by);
}
