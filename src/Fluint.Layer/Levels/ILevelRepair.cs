//
// ILevelRepair.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Localization;

namespace Fluint.Layer.Levels;

/// <summary>
///     Knows how to repair problems that rules find. Every class that implements this is found by the module scan, so a module can repair
///     what its own rules find, and also what those of others do.
/// </summary>
/// <remarks>
///     <para>Like a rule, it keeps nothing between calls and only reads. It says what would have to be done, as ordinary operations.</para>
///     <para>
///         It may be wrong: <see cref="ILevelChecker.RepairsFor" /> tries each repair on a copy of the level first, and only offers those that
///         work. So a repair that is only a good guess is fine. When there is no good one, return none; then there is only the sentence.
///     </para>
/// </remarks>
/// <example>
///     <code>
///         public sealed class LetItRoll : ILevelRepair
///         {
///             public IReadOnlyCollection&lt;string&gt; Codes => ["stands_still"];
///
///             public IEnumerable&lt;LevelRepair&gt; Find(LevelDocument document, LevelFinding finding)
///             {
///                 yield return new LevelRepair("set_free", new LocalText("repair.set_free", "Set it free"),
///                     LevelJson.Serialize(new { op = "set_loose", objects = new[] { finding.About[0].ToString() } }));
///             }
///         }
///     </code>
/// </example>
[Initialization(InitializationMethod.Instanced)]
public interface ILevelRepair : IModule
{
    /// <summary>The <see cref="LevelFinding.Code" />s it has something for.</summary>
    IReadOnlyCollection<string> Codes
    {
        get;
    }

    /// <summary>What could be done about a problem, the most likely first.</summary>
    /// <param name="document">The level. It is not changed.</param>
    /// <param name="finding">With one of the <see cref="Codes" />.</param>
    IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding);
}

/// <summary>One way to repair a problem. Whoever wants it gives <paramref name="Operations" /> to the <see cref="ILevelEditor" />, which makes it one undo step.</summary>
/// <param name="Id">
///     Lower-case words, for example <c>set_free</c>. Several with the same id are tries at the same thing: the first one that works is offered, and
///     the others are not.
/// </param>
/// <param name="Title">What the button says, in two or three plain words.</param>
/// <param name="Operations">As JSON, see <see cref="ILevelEditor.ExecuteJson" />. Name objects by their ids.</param>
public sealed record LevelRepair(string Id, LocalText Title, string Operations);
