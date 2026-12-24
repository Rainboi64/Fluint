//
// IPrefabs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels;

/// <summary>
///     Reads the prefabs that levels use. A prefab is a file in the form of a level (<c>prefabs/door.prefab</c>); a level holds
///     only links to it, see <see cref="PrefabLink" />.
/// </summary>
/// <remarks>
///     <para>
///         Stateless: what was read is kept in <see cref="LevelDocument.Prefabs" />. Reading through
///         <see cref="LevelDocument.PiecesOf" /> and the like never opens a file, so somebody has to call
///         <see cref="Update" />: <see cref="ILevelDocuments" /> after opening, <see cref="ILevelEditor" /> with every edit, the
///         level commands before they run, and the map editor on every frame.
///     </para>
///     <para>
///         <b>Limits.</b> A file from outside may contain anything, and a few small prefabs inside each other can stand for
///         billions of objects. So how deep they go and how much they hold is counted before anything is built. What goes
///         beyond that, is missing, damaged or contains itself is shown as a placeholder with the reason, and nothing is lost.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IPrefabs : IModule
{
    /// <summary>
    ///     Reads what is new or has changed since the last call, and lets living objects grow. The level does not count as changed
    ///     by it, and there is nothing to undo. Costs next to nothing when nothing happened.
    /// </summary>
    /// <param name="document">The level.</param>
    /// <param name="patience">
    ///     How long to wait for living objects. Nothing for a window, which shows what there is; <see cref="TimeSpan.MaxValue" /> for
    ///     whoever needs everything, such as an export. It ends in any case, because growing has a limit.
    /// </param>
    /// <returns>Whether copies may look different now.</returns>
    bool Update(LevelDocument document, TimeSpan patience = default);

    /// <summary>What is in a prefab, for placing a copy of it in a level.</summary>
    /// <param name="document">The level, or the prefab, that the copy is for.</param>
    /// <param name="path">For example <c>prefabs/door.prefab</c>.</param>
    /// <exception cref="LevelEditException">
    ///     It cannot be shown, or the document is itself a prefab that would then contain itself. The message has the chain.
    /// </exception>
    PrefabContent Require(LevelDocument document, string path);

    /// <summary>Makes sure that a prefab does not contain itself once the document is saved under this path.</summary>
    /// <exception cref="LevelEditException">It would. The message has the chain.</exception>
    void CheckCycle(LevelDocument document, string path);

    /// <summary>Makes sure that a document can be a prefab under this path: it does not contain itself, and is not too deep or too large.</summary>
    /// <exception cref="LevelEditException">It cannot.</exception>
    void CheckUsable(LevelDocument document, string path);
}
