//
// ComponentAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Ecs;

/// <summary>
///     Gives a component struct a stable name, which makes it part of the document: it is written to change
///     records and snapshots, and therefore saved and replicated.
/// </summary>
/// <remarks>
///     The name, not the CLR type name, is what a saved row or a network message stores. Renaming the struct or
///     moving it to another assembly keeps old files readable as long as this name stays the same. A component
///     struct without a name is runtime-only: it lives in the registry but never leaves the process.
///     <para>
///         <see cref="Levels.Materials.MaterialPartAttribute" /> is one with a description, for the parts of materials.
///         <see cref="DependencyInjection.ModuleFile" /> looks for both by name before it loads a module.
///     </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public class ComponentAttribute : Attribute
{
    public ComponentAttribute(string name)
    {
        Name = name;
    }

    /// <summary>The stable name, for example <c>fluint.transform</c>. Prefix it with the module's name.</summary>
    public string Name
    {
        get;
    }
}
