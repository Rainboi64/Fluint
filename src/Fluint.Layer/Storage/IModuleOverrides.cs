//
// IModuleOverrides.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Storage;

/// <summary>
///     The user's choices about module loading. Only the overrides are stored, never the full list of modules:
///     that list is found again by scanning the <c>base</c> folder at every start.
/// </summary>
/// <remarks>
///     Two kinds of override exist. An assembly can be disabled, which skips every module inside that DLL. And
///     when two modules implement the same interface, one of them can be named as the one to use.
///     Assembly names are compared without case, directory or ".dll"
///     (see <see cref="ModuleOverrideSet.NormalizeAssemblyName" />).
/// </remarks>
public interface IModuleOverrides
{
    bool IsAssemblyDisabled(string assemblyName);

    /// <summary>
    ///     Disables or re-enables a module assembly. Takes effect at the next start.
    /// </summary>
    void SetAssemblyDisabled(string assemblyName, bool disabled);

    /// <summary>
    ///     Switches one module class off or on again, by full type name. For an instanced class (a command, a
    ///     job), where there is no other implementation to prefer. Takes effect at the next start.
    /// </summary>
    void SetImplementationDisabled(string implementation, bool disabled);

    /// <summary>
    ///     The full type name of the implementation chosen for an interface, or null when no choice was made.
    /// </summary>
    /// <param name="abstraction">Full name of the module interface, e.g. <c>Fluint.Layer.Diagnostics.ILogger</c>.</param>
    string? GetPreferredImplementation(string abstraction);

    /// <summary>
    ///     Chooses which implementation is used for an interface, replacing any earlier choice.
    /// </summary>
    void SetPreferredImplementation(string abstraction, string implementation);

    /// <summary>
    ///     Removes the choice for an interface. Returns true when there was one.
    /// </summary>
    bool ClearPreferredImplementation(string abstraction);

    /// <summary>
    ///     Every override, read in one go. This is what the module loader should take at startup.
    /// </summary>
    ModuleOverrideSet Snapshot();
}
