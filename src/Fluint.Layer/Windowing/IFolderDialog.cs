//
// IFolderDialog.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Threading.Tasks;

namespace Fluint.Layer.Windowing;

/// <summary>The dialog of the system in which a person chooses a folder.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IFolderDialog : IModule
{
    /// <summary>Whether this system has one. Without it nothing should offer to choose a folder.</summary>
    bool IsAvailable
    {
        get;
    }

    /// <summary>Shows it. The editor goes on drawing meanwhile, so look once per frame whether the task has ended. Only from the main thread.</summary>
    /// <param name="message">What the folder is for, in the language of the person.</param>
    /// <param name="from">The folder that it begins in, or null for the one the system remembers.</param>
    /// <returns>The folder, or null when the person has chosen none. While one is open, its own task again.</returns>
    Task<string?> ChooseAsync(string message, string? from = null);
}
