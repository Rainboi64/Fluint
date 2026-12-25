//
// ITheme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;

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

    /// <summary>Whole looks to choose from. The first one is what the defaults say.</summary>
    IReadOnlyList<ThemePreset> Presets
    {
        get;
    }

    /// <summary>Gives every role the value it has in a preset. What was there before comes back with <see cref="Undo" />.</summary>
    /// <param name="preset">Its id.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <returns>What changed, or null when everything looks like that already.</returns>
    /// <exception cref="ThemeException">There is no such preset, or it cannot be saved. Nothing has changed.</exception>
    ThemeChange? Use(string preset, string by);

    /// <summary>Takes back the newest change that is still there, whoever made it. Call it again for the one before.</summary>
    /// <exception cref="ThemeException">There is nothing to take back, or it cannot be saved.</exception>
    ThemeChange Undo(string by);
}

/// <summary>A look with a name, which somebody can go back to.</summary>
/// <param name="Id">What commands call it. Never translated.</param>
/// <param name="Title">What a person sees.</param>
/// <param name="Description">What it looks like, in a sentence.</param>
/// <param name="Values">All of its values.</param>
public sealed record ThemePreset(string Id, string Title, string Description, ThemeValues Values)
{
    /// <summary>Whether everything looks like this.</summary>
    public bool Is(ThemeValues values)
    {
        return ThemeRole.All.All(role => values[role] == Values[role]);
    }
}

/// <param name="Text">What happened, as a sentence.</param>
/// <param name="Roles">The names of the roles that have another value now.</param>
/// <param name="IsUndo">Whether it took back an earlier change.</param>
public sealed record ThemeChange(string Text, IReadOnlyList<string> Roles, bool IsUndo);
