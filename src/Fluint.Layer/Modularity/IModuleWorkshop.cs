//
// IModuleWorkshop.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;

namespace Fluint.Layer.Modularity;

/// <summary>
///     Takes a module from source code to running code: create, edit, build, test in a separate process, swap in,
///     go back. This is what a person, a console command or an AI agent works with.
/// </summary>
/// <remarks>
///     <para>
///         <b>This runs code with all the permissions of the user.</b> A test process protects the running
///         program from a crash, not the computer from harmful code; .NET has no sandbox inside a process. So
///         everything here is off unless Fluint was started with <c>--hotswap &lt;folder&gt;</c>, works only
///         inside that folder, and is written to the log in the application database.
///     </para>
///     <para>
///         Methods throw <see cref="DependencyInjection.ModuleException" /> for a request that makes no sense (hot
///         swapping is off, a path outside the folder, a version that does not exist). A build, test or swap that
///         was carried out and failed is reported in the result.
///     </para>
///     <para>Building and testing take seconds; do not call them on the main thread of a program with a window.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IModuleWorkshop : IModule
{
    bool Enabled
    {
        get;
    }

    /// <summary>The folder with one subfolder per module.</summary>
    string SourceFolder
    {
        get;
    }

    /// <summary>The modules that have source code here.</summary>
    IReadOnlyList<string> SourceModules
    {
        get;
    }

    /// <summary>Starts a new module from the template. The name becomes its folder, assembly and namespace.</summary>
    /// <returns>The module's source folder.</returns>
    string Create(string module);

    /// <summary>The files of a module, relative to its folder.</summary>
    IReadOnlyList<string> ListFiles(string module);

    string ReadFile(string module, string path);

    void WriteFile(string module, string path, string content);

    /// <summary>Compiles the module's source and, when that works, stores the result as a version.</summary>
    BuildReport Build(string module, CancellationToken cancellation = default);

    /// <summary>
    ///     Starts a second Fluint that loads the version, builds each of its classes and runs its
    ///     <see cref="ModuleTestAttribute" /> methods.
    /// </summary>
    TrialReport Test(string module, int version, CancellationToken cancellation = default);

    /// <summary>Swaps a version in. Only versions that passed <see cref="Test" /> are accepted.</summary>
    SwapReport Swap(string module, int version);

    /// <summary>Builds, tests and swaps, and stops at the first step that fails.</summary>
    UpdateReport Update(string module, CancellationToken cancellation = default);

    /// <summary>
    ///     Asks the person at the window whether a built version may be tested and swapped in, and returns at once. If they
    ///     allow it, both happen in the background. This is how an agent gets its module to run:
    ///     <see cref="Test" /> already runs the module's code, so the question comes before it.
    /// </summary>
    /// <param name="module">The module.</param>
    /// <param name="version">
    ///     A version from <see cref="Build" />. The answer counts for this version alone and only once, and only while the
    ///     module's source is still what the version was built from.
    /// </param>
    /// <param name="words">One sentence for the person: what the module does.</param>
    Approvals.ApprovalRequest AskToUpdate(string module, int version, string words);

    /// <summary>
    ///     Goes back to the newest tested version before the current one, or, when there is none, to the DLL that
    ///     came with Fluint.
    /// </summary>
    SwapReport RollBack(string module);

    /// <summary>Every stored version of a module, oldest first.</summary>
    IReadOnlyList<Storage.ModuleVersionRecord> GetVersions(string module);

    /// <summary>What was created, written, built, tried and swapped, and by whom. Newest first.</summary>
    IReadOnlyList<Storage.ModuleLogEntry> GetLog(int count);

    /// <summary>
    ///     Runs <see cref="Update" /> whenever a source file of the module changes, until the result is disposed.
    /// </summary>
    /// <param name="onUpdated">Called on a background thread after every attempt.</param>
    IDisposable Watch(string module, Action<UpdateReport> onUpdated);
}
