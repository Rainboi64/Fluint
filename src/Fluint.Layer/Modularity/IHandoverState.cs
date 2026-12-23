//
// IHandoverState.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Modularity;

/// <summary>
///     Optional, for a singleton or instanced module class: lets the version that is being replaced pass its
///     state to the version that replaces it (the "memento" pattern).
/// </summary>
/// <remarks>
///     <para>
///         The state is text on purpose. An object would still belong to a class of the old DLL: the new
///         version could not cast it, and holding it would keep the old DLL in memory.
///     </para>
///     <para>
///         Use it for small things that are annoying to lose, like a counter or an open tab. Anything a user
///         would miss after a restart belongs in the document, the ECS registry or application storage.
///     </para>
///     <para>
///         During a swap, <see cref="CaptureState" /> runs on the old object and
///         <see cref="RestoreState" /> on the new one, both on the main thread and before the switch. If either
///         throws, the swap is cancelled and the old object stays in use, so capturing must not change it.
///         Objects are matched by module interface (singletons) or full class name (instanced modules).
///     </para>
/// </remarks>
public interface IHandoverState
{
    /// <summary>The format number of what <see cref="CaptureState" /> returns. Increase it when the format changes.</summary>
    int StateVersion
    {
        get;
    }

    /// <summary>Writes the state as text, usually JSON.</summary>
    string CaptureState();

    /// <summary>
    ///     Reads state another version wrote. <paramref name="version" /> is that version's
    ///     <see cref="StateVersion" />, which can be higher than this one after going back to an older version.
    ///     Ignore what you do not understand.
    /// </summary>
    void RestoreState(int version, string state);
}
