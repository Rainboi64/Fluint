//
// IMaterials.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Values;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     The materials of the project. A material is a file, <c>materials/wood.material</c>, that all levels share: change it once,
///     and every face made of it changes. See <see cref="MaterialFiles" /> for how a name leads to a file.
/// </summary>
/// <remarks>
///     <para>
///         <b>Files.</b> Every member follows the disk first, which costs next to nothing when nothing happened. So what Git or
///         another program changed is there without asking. A file that is damaged, or has a mistake in one part, breaks nothing:
///         see <see cref="Material.Problems" />.
///     </para>
///     <para>
///         <b>Parts</b> come from modules, see <see cref="MaterialPartAttribute" />, and follow them when they are loaded, replaced
///         and removed. The file is the truth: a part that nobody knows, and a value that its part does not know, stay in it as
///         somebody wrote them.
///     </para>
///     <para>
///         <b>Undo</b> is one history for everybody, apart from that of levels, as for the theme. What another program has written
///         since is never overwritten by it.
///     </para>
///     <para>Stateless: everything is kept in <see cref="LevelWorkspace.Materials" />.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IMaterials : IModule
{
    /// <summary>Goes up when any material changed, whoever did it. Remember it and compare; there is no event.</summary>
    long Version
    {
        get;
    }

    /// <summary>Every material that has a file or is a script, sorted by name.</summary>
    IReadOnlyList<Material> All
    {
        get;
    }

    /// <summary>Why not all files of materials were read, or null.</summary>
    string? Problem
    {
        get;
    }

    /// <summary>The parts that a material can have, sorted by name, <c>surface</c> first.</summary>
    IReadOnlyList<MaterialPartInfo> Parts
    {
        get;
    }

    /// <summary>The same for one material, whether it has a file or not: with the settings of its script as the values of the part <c>settings</c>.</summary>
    /// <returns>Without the part <c>settings</c> when it has no script.</returns>
    IReadOnlyList<MaterialPartInfo> PartsOf(string name);

    /// <summary>The newest change that was made here, to tell the person at the screen and offer to take it back.</summary>
    MaterialChange? LastChange
    {
        get;
    }

    /// <summary>The material for the name on a face, or null when it has no file and no script.</summary>
    Material? Find(string name);

    /// <summary>What is wrong with the materials that a level uses, in sentences.</summary>
    IReadOnlyList<string> ProblemsIn(LevelDocument document);

    /// <summary>Makes files for new materials, in one step.</summary>
    /// <param name="materials">By name: values as for <see cref="Set" />.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <param name="refused">
    ///     With a list, those that cannot be made are left out and explained there. Without one, nothing is made then.
    /// </param>
    /// <returns>Null when there was nothing to make.</returns>
    /// <exception cref="LevelEditException">One of them exists, or a name or value is not allowed, and there is no list for that.</exception>
    MaterialChange? Make(IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<string, string>>> materials, string by, IList<string>? refused = null);

    /// <summary>Changes values of a material, all or none. One that is only a script gets a file for them.</summary>
    /// <param name="name">The material.</param>
    /// <param name="values">
    ///     <c>fire.burns</c> and what a person would type, such as <c>0.7</c>. An empty text takes an optional value away. The name
    ///     of a part alone, with an empty text, adds the part with its defaults. A setting of its script is <c>settings.Rust</c>.
    /// </param>
    /// <param name="by">Who does it, for the message.</param>
    /// <returns>Null when nothing is different.</returns>
    /// <exception cref="LevelEditException">It is not allowed. The message says what is.</exception>
    MaterialChange? Set(string name, IReadOnlyList<KeyValuePair<string, string>> values, string by);

    /// <summary>Takes a part out of a material, also one that no loaded module knows.</summary>
    /// <exception cref="LevelEditException">It has no such part.</exception>
    MaterialChange RemovePart(string name, string part, string by);

    /// <summary>Deletes the file of a material, and the script that is the same material. Ask <see cref="ILevelLinks" /> first who uses it; this does not.</summary>
    /// <exception cref="LevelEditException">There is no such material.</exception>
    MaterialChange Delete(string name, string by);

    /// <summary>Takes back the newest change, whoever made it.</summary>
    /// <exception cref="LevelEditException">There is none, or another program has changed the file since. Then that change is given up.</exception>
    MaterialChange Undo(string by);
}

/// <summary>What a module says about a part. Only text and numbers, so it can be kept.</summary>
/// <param name="Name">As in files, for example <c>fire</c>.</param>
/// <param name="Title">For the screen.</param>
/// <param name="Description">What it is for.</param>
/// <param name="Module">The module it comes from.</param>
/// <param name="Values">Enough to draw it, check it and explain it.</param>
/// <param name="Problem">Why it cannot be used, for whoever wrote the module, or null.</param>
public sealed record MaterialPartInfo(string Name, string Title, string Description, string Module, IReadOnlyList<ValueInfo> Values, string? Problem = null);
