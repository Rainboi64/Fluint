//
// ContractCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Checks that a module fits the <c>Fluint.Layer</c> that is running.
/// </summary>
/// <remarks>
///     A compiled DLL lists every type and member it uses from other DLLs, by name and signature. .NET only looks
///     them up when the code that uses them runs for the first time, so a module built against another
///     <c>Fluint.Layer</c> loads fine and fails later, in the middle of something. This looks all of them up at once.
///     Comparing version numbers instead would be easier but wrong both ways: most changes to
///     <c>Fluint.Layer</c> do not touch what a given module uses.
/// </remarks>
internal static class ContractCheck
{
    /// <summary>Loads every type of the module and resolves every reference. Returns the types.</summary>
    /// <exception cref="ModuleException">The module does not fit. The message lists what is missing.</exception>
    public static Type[] Validate(Assembly assembly, string path)
    {
        Type[] types;

        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            // For example: IJob got a new method, and the module's job class does not have it.
            throw Incompatible(assembly, exception.LoaderExceptions.OfType<Exception>().Select(loader => loader.Message));
        }

        var missing = FindMissing(assembly, path);
        return missing.Count == 0 ? types : throw Incompatible(assembly, missing);
    }

    private static IReadOnlyList<string> FindMissing(Assembly assembly, string path)
    {
        using var stream = File.OpenRead(path);
        using var file = new PEReader(stream);
        var metadata = file.GetMetadataReader();
        var module = assembly.ManifestModule;
        var missing = new List<string>();

        foreach (var handle in metadata.TypeReferences)
        {
            Try(() => module.ResolveType(MetadataTokens.GetToken(handle)));
        }

        // When a type is missing, so are all its members. One line per type is enough.
        if (missing.Count > 0)
        {
            return missing;
        }

        foreach (var handle in metadata.MemberReferences)
        {
            Try(() => module.ResolveMember(MetadataTokens.GetToken(handle)));
        }

        return missing;

        void Try(Action resolve)
        {
            try
            {
                resolve();
            }
            catch (Exception exception) when (exception is TypeLoadException or MissingMemberException
                                                  or FileNotFoundException)
            {
                missing.Add(exception.Message);
            }
            catch (Exception exception) when (exception is ArgumentException or BadImageFormatException)
            {
                // A member of a generic type cannot be looked up without its type arguments. Skip it; its type
                // was checked above.
            }
        }
    }

    private static ModuleException Incompatible(Assembly assembly, IEnumerable<string> problems)
    {
        return new ModuleException(
            $"{assembly.GetName().Name} was built against a different Fluint.Layer than the one that is running, or " +
            $"needs a DLL that is not there: {string.Join(" ", problems.Distinct().Take(5))} Build it again with " +
            "this version of Fluint.");
    }
}
