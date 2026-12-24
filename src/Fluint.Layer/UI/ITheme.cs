//
// ITheme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.UI;

/// <summary>The look of all of Fluint: one set of named colours and sizes that everything on the screen is drawn with.</summary>
/// <remarks>
///     Read <see cref="Current" /> on every frame. There is no event on purpose: a subscription would keep a module that was
///     replaced in memory. Changing something also saves it, and has its own undo, because the theme is not part of a level.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ITheme : IModule
{
    ThemeValues Current
    {
        get;
    }

    /// <summary>The newest change since the start of the program, to tell the person about it. Null when there was none.</summary>
    ThemeChange? LastChange
    {
        get;
    }

    /// <summary>Changes some roles, all or none of them.</summary>
    /// <param name="values">Names of roles and their new values, written like in the theme file.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <param name="amend">
    ///     True while something is dragged: this belongs to the change before, so that the whole drag is taken back at once. It
    ///     counts only when that one was made by the same caller for the same roles, and is a change of its own otherwise.
    /// </param>
    /// <returns>What changed, or null when everything had these values already.</returns>
    /// <exception cref="ThemeException">A name or value is wrong, or it cannot be saved. Nothing has changed.</exception>
    ThemeChange? Set(IEnumerable<KeyValuePair<string, string>> values, string by, bool amend = false);

    /// <summary>Gives roles their default again; all of them when none is named.</summary>
    /// <param name="roles">Their names.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <returns>What changed, or null when they had their defaults already.</returns>
    /// <exception cref="ThemeException">A name is wrong, or it cannot be saved. Nothing has changed.</exception>
    ThemeChange? Reset(IReadOnlyCollection<string> roles, string by);

    /// <summary>Takes back the newest change that is still there, whoever made it. Call it again for the one before.</summary>
    /// <exception cref="ThemeException">There is nothing to take back, or it cannot be saved.</exception>
    ThemeChange Undo(string by);
}

/// <param name="Text">What happened, as a sentence.</param>
/// <param name="Roles">The names of the roles that have another value now.</param>
/// <param name="IsUndo">Whether it took back an earlier change.</param>
public sealed record ThemeChange(string Text, IReadOnlyList<string> Roles, bool IsUndo);
