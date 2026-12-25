//
// GraphicsBackendSelector.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Runtime;

/// <summary>
///     Leaves exactly one graphics backend switched on in a module manifest. All of them sit in the modules folder
///     and implement the same interfaces, so without this the loader would have to pick one by name.
///     <para>
///         Backends are recognised by <see cref="GraphicsBackendAttribute" /> on their assembly, not by file name.
///     </para>
/// </summary>
public static class GraphicsBackendSelector
{
    private sealed record Candidate(string Assembly, GraphicsBackendAttribute Backend)
    {
        public bool IsSupported => Backend.Platforms.Length == 0 ||
                                   Backend.Platforms.Any(OperatingSystem.IsOSPlatform);

        public bool Answers(string name)
        {
            return Backend.Aliases.Append(Backend.Name)
                .Any(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    ///     Switches off every backend but one, for this run only.
    /// </summary>
    /// <param name="manifest">The manifest to change. Backends already switched off in it are not considered.</param>
    /// <param name="requested">
    ///     The name of the backend to use, or null for the preferred one of this operating system.
    /// </param>
    /// <param name="relativeTo">The folder relative DLL paths in the manifest start from.</param>
    /// <returns>The name of the chosen backend, or null when the manifest contains no backend at all.</returns>
    /// <exception cref="ModuleException">The requested backend does not exist or cannot run here.</exception>
    public static string Select(ModuleManifest manifest, string requested, string relativeTo)
    {
        return Select(manifest, requested, relativeTo, null);
    }

    /// <param name="loader">Knows the modules that are part of the program.</param>
    internal static string Select(ModuleManifest manifest, string requested, string relativeTo, ModuleLoader loader)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var candidates = new List<Candidate>();
        var families = new List<(string Assembly, string Family)>();

        foreach (var (name, assembly) in LoadAssemblies(manifest, relativeTo, loader))
        {
            if (assembly.GetCustomAttribute<GraphicsBackendAttribute>() is { } backend)
            {
                candidates.Add(new Candidate(name, backend));
            }

            if (assembly.GetCustomAttribute<GraphicsBackendFamilyAttribute>() is { } family)
            {
                families.Add((name, family.Family));
            }
        }

        if (candidates.Count == 0)
        {
            return requested == null
                ? null
                : throw new ModuleException(
                    $"The graphics backend \"{requested}\" was requested, but no backend is installed.");
        }

        var chosen = Choose(candidates, requested);

        foreach (var candidate in candidates.Where(candidate => candidate != chosen))
        {
            manifest.DeactivateAssembly(candidate.Assembly);
        }

        foreach (var (assembly, family) in families.Where(entry => entry.Family != chosen.Backend.Family))
        {
            manifest.DeactivateAssembly(assembly);
        }

        return chosen.Backend.Name;
    }

    private static Candidate Choose(List<Candidate> candidates, string requested)
    {
        var usable = string.Join(", ", candidates.Where(candidate => candidate.IsSupported)
            .OrderByDescending(candidate => candidate.Backend.Priority)
            .Select(candidate => candidate.Backend.Name));

        if (requested == null)
        {
            return candidates.Where(candidate => candidate.IsSupported)
                       .OrderByDescending(candidate => candidate.Backend.Priority)
                       .ThenBy(candidate => candidate.Backend.Name, StringComparer.Ordinal)
                       .FirstOrDefault() ??
                   throw new ModuleException("None of the installed graphics backends runs on this operating system.");
        }

        var match = candidates.FirstOrDefault(candidate => candidate.Answers(requested)) ??
                    throw new ModuleException(
                        $"There is no graphics backend called \"{requested}\". Available here: {usable}.");

        return match.IsSupported
            ? match
            : throw new ModuleException(
                $"The {match.Backend.Name} backend does not run on this operating system. Available here: {usable}.");
    }

    private static IEnumerable<(string Name, Assembly Assembly)> LoadAssemblies(ModuleManifest manifest,
        string relativeTo, ModuleLoader loader)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var module in manifest.ActiveModules().ToArray())
        {
            if (string.IsNullOrWhiteSpace(module.AssemblyPath) || !seen.Add(module.AssemblyPath))
            {
                continue;
            }

            var path = Path.GetFullPath(module.AssemblyPath.Replace('\\', Path.DirectorySeparatorChar), relativeTo);

            if (loader?.BuiltIn(path) is { } builtIn)
            {
                yield return (builtIn.GetName().Name, builtIn);
                continue;
            }

            // Only the DLLs this is about are loaded here. Loading a module that can be swapped would add a second
            // copy of it that never goes away.
            if (!ModuleFile.HasAttribute(path, typeof(GraphicsBackendAttribute), typeof(GraphicsBackendFamilyAttribute)))
            {
                continue;
            }

            Assembly assembly;
            try
            {
                assembly = Assembly.LoadFrom(path);
            }
            catch (Exception)
            {
                // LoadManifest tries again and explains what is wrong.
                continue;
            }

            yield return (assembly.GetName().Name, assembly);
        }
    }
}
