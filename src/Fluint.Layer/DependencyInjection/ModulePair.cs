// 
// ModulePair.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

namespace Fluint.Layer.DependencyInjection;

/// <summary>One entry of <c>moduleManifest.json</c>: a module class and the interface it is loaded for.</summary>
/// <param name="Abstraction">Full name of the module interface.</param>
/// <param name="Implementation">Full name of the class that implements it.</param>
/// <param name="Assembly">Full name of the assembly the class lives in.</param>
/// <param name="AssemblyPath">
///     Where the DLL is. Relative paths are relative to the folder the manifest is in; absolute paths (written by
///     older versions) still work.
/// </param>
/// <param name="InitializationMethod">The lifetime. Stored as a number: 0 transient, 1 singleton, 2 instanced.</param>
/// <param name="Active">
///     Set to <c>false</c> to make the loader skip this class. This is how one implementation is chosen when
///     several classes implement the same interface. The choice survives <c>--rebuild</c>.
/// </param>
public record ModulePair(
    string Abstraction,
    string Implementation,
    string Assembly,
    string AssemblyPath,
    InitializationMethod InitializationMethod,
    bool Active = true);
