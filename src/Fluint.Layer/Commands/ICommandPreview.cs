//
// ICommandPreview.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Commands;

/// <summary>Shows what a command would do while somebody is still writing the call. For the module that has the command.</summary>
/// <remarks>
///     <para>
///         <b>Only a picture of it.</b> Nothing that is saved, can be undone or is seen by other programs may change: the call may come
///         out differently or never come. What cannot be shown is left out without a word, because the call itself will say what is wrong.
///     </para>
///     <para>
///         Everything here is called on the main thread. Keep what is shown in a data class of <c>Fluint.Layer</c> and not in the module,
///         so that <see cref="End" /> also works when the module was replaced in between.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface ICommandPreview : IModule
{
    /// <summary>The name of the command.</summary>
    string Command
    {
        get;
    }

    /// <summary>More of the call is written. At most once per frame, so it should take no longer than a part of one.</summary>
    /// <returns>Whether there is more to show than was done now. Then it is asked again in the next frame.</returns>
    bool Show(CommandDraft draft);

    /// <summary>The call has just been run, or will not come: what was shown of it goes. In the same frame as what the call really did.</summary>
    void End(CommandDraft draft);
}
