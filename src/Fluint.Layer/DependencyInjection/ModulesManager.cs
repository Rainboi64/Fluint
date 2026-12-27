//
// ModulesManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Finds module classes in DLLs. Two steps: <see cref="GenerateManifest" /> scans a folder and describes what
///     it found, <see cref="LoadManifest" /> turns the active entries of that description into registrations.
/// </summary>
public static class ModulesManager
{
    /// <summary>
    ///     Scans every DLL in <paramref name="modulesFolder" /> and lists the module classes in them.
    /// </summary>
    /// <param name="modulesFolder">The folder to scan.</param>
    /// <param name="previous">
    ///     The manifest that is being replaced, if there is one. Choices made in it are kept: entries that were
    ///     <c>"Active": false</c> stay off, and so do its <see cref="ModuleManifest.InactiveAssemblies" />.
    /// </param>
    /// <param name="relativeTo">
    ///     The folder the manifest will be saved in. DLL paths under it are written relative to it, so the whole
    ///     folder can be moved or copied. Defaults to the application's folder.
    /// </param>
    /// <remarks>
    ///     The result is the same on every machine: DLLs are read in alphabetical order, and classes in the order
    ///     they are stored in the DLL. Several classes for one interface are all listed as active; the choice
    ///     between them is made when the manifest is loaded (see <see cref="ModuleCollection" />).
    /// </remarks>
    /// <exception cref="ModuleException">A class has several module interfaces and none is the obvious one.</exception>
    public static ModuleManifest GenerateManifest(string modulesFolder, ModuleManifest previous = null,
        string relativeTo = null)
    {
        if (!Directory.Exists(modulesFolder))
        {
            ConsoleHelper.WriteWarning(
                $"The modules folder \"{modulesFolder}\" does not exist, so no modules were found.");
            return new ModuleManifest([]) { InactiveAssemblies = previous?.InactiveAssemblies ?? [] };
        }

        return Scan(new ModuleLoader(modulesFolder), Directory.GetFiles(modulesFolder, "*.dll"), previous, relativeTo);
    }

    /// <summary>Does the work of <see cref="GenerateManifest" /> for a given list of files.</summary>
    internal static ModuleManifest Scan(ModuleLoader loader, IEnumerable<string> paths, ModuleManifest previous,
        string relativeTo)
    {
        relativeTo ??= AppContext.BaseDirectory;

        var assemblies = new List<Assembly>();
        var files = loader.Inspect(paths
            .Select(Path.GetFullPath)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => file, StringComparer.Ordinal));

        foreach (var file in OnlyModules(files))
        {
            // A DLL that is switched off is not loaded at all, so one that crashes on loading can be disabled.
            if (previous?.IsAssemblyActive(file.Name) == false)
            {
                continue;
            }

            try
            {
                var assembly = loader.Load(file.Path);

                if (!assemblies.Contains(assembly))
                {
                    assemblies.Add(assembly);
                }
            }
            catch (Exception e)
            {
                ConsoleHelper.WriteWarning(
                    $"Could not load \"{file.Path}\", its modules are skipped. {e.GetType().Name}: {e.Message}");
            }
        }

        var deactivated = (previous?.Modules ?? [])
            .Where(pair => !pair.Active)
            .Select(Identity)
            .ToHashSet();

        var modules = new List<ModulePair>();

        foreach (var type in assemblies.SelectMany(GetModulesFromAssembly))
        {
            if (!TryGetParentModule(type, out var parent))
            {
                continue;
            }

            var initializationMethod = GetLifetime(parent);

            if (initializationMethod is null)
            {
                ConsoleHelper.WriteWarning(
                    $"{TypeNames.Describe(parent)} has no [Initialization] attribute, so " +
                    $"{TypeNames.Describe(type)} is loaded as Transient.");
                initializationMethod = InitializationMethod.Transient;
            }

            var pair = new ModulePair(
                parent.FullName ?? parent.Name, type.FullName ?? type.Name,
                type.Assembly.FullName, MakeRelative(loader.GetPath(type.Assembly), relativeTo),
                initializationMethod.Value);

            modules.Add(deactivated.Contains(Identity(pair)) ? pair with { Active = false } : pair);
        }

        // OrderBy is a stable sort: entries with the same lifetime keep the order they were found in.
        // (List.Sort is not stable, which made the manifest order differ from run to run.)
        return new ModuleManifest(modules.OrderBy(pair => (int)pair.InitializationMethod))
        {
            InactiveAssemblies = previous?.InactiveAssemblies ?? []
        };
    }

    /// <summary>
    ///     Loads the DLLs named by the active entries of <paramref name="manifest" /> and registers their module
    ///     classes. Inactive entries are skipped, and a DLL with no active entry is not loaded at all.
    /// </summary>
    /// <param name="manifest">The manifest to load.</param>
    /// <param name="relativeTo">
    ///     The folder relative DLL paths in the manifest start from. Defaults to the application's folder.
    /// </param>
    /// <param name="configure">
    ///     Called with the collection after every module was registered and before conflicts are reported. The
    ///     host uses it to add what a scan cannot find, such as
    ///     <see cref="ModuleCollection.AddInstance(Type, object)" /> for an object it already built.
    /// </param>
    /// <remarks>
    ///     When several active classes implement the same interface, one is picked by the rule described on
    ///     <see cref="ModuleCollection" /> and a warning names all of them. The same goes for a module that
    ///     implements a type the host registered an instance for: the instance wins. The result is in
    ///     <see cref="ModuleCollection.Conflicts" />.
    /// </remarks>
    public static ModuleCollection LoadManifest(ModuleManifest manifest, string relativeTo = null,
        Action<ModuleCollection> configure = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        relativeTo ??= AppContext.BaseDirectory;

        var moduleCollection = new ModuleCollection();
        var loader = new ModuleLoader(Path.Combine(relativeTo, Runtime.InstanceManager.ModulesFolderName));

        Register(manifest, loader, relativeTo, moduleCollection);
        configure?.Invoke(moduleCollection);
        ReportConflicts(moduleCollection);
        return moduleCollection;
    }

    internal static void ReportConflicts(ModuleCollection collection)
    {
        foreach (var conflict in collection.Conflicts)
        {
            ConsoleHelper.WriteWarning($"Module conflict: {conflict}");
        }
    }

    /// <summary>Loads the active entries of a manifest and adds their classes to a collection.</summary>
    internal static void Register(ModuleManifest manifest, ModuleLoader loader, string relativeTo,
        ModuleCollection moduleCollection)
    {
        var assemblies = new Dictionary<string, Assembly>(StringComparer.Ordinal);

        // All of them before the first one is loaded: see ModuleLoader.Inspect.
        loader.Inspect(manifest.ActiveModules()
            .Where(module => !string.IsNullOrWhiteSpace(module.AssemblyPath))
            .Select(module => ResolvePath(module, relativeTo))
            .Distinct());

        foreach (var module in manifest.Modules)
        {
            if (!manifest.IsActive(module))
            {
                continue;
            }

            var assembly = LoadAssembly(module, relativeTo, assemblies, loader);
            var type = assembly?.GetType(module.Implementation, false);

            if (assembly is not null && type is null)
            {
                ConsoleHelper.WriteWarning(
                    $"The module manifest lists {module.Implementation}, but \"{module.AssemblyPath}\" no longer " +
                    "contains it. The entry is skipped. Start with --rebuild to refresh the manifest.");
            }

            // Abstract classes cannot be created. Older manifests list them (Fluint.Layer.Graphics.API.Shader).
            if (type is null || !IsModuleClass(type) || !TryGetParentModule(type, out var parent))
            {
                continue;
            }

            if (module.InitializationMethod != InitializationMethod.Instanced
                && module.Abstraction != (parent.FullName ?? parent.Name))
            {
                ConsoleHelper.WriteWarning(
                    $"The module manifest says {module.Implementation} implements {module.Abstraction}, but the " +
                    $"class now implements {TypeNames.Describe(parent)}. Using what the class says. Start with " +
                    "--rebuild to refresh the manifest.");
            }

            try
            {
                // The lifetime comes from the manifest, not the attribute, so it can be overridden there.
                moduleCollection.AddModule(parent, type, module.InitializationMethod);
            }
            catch (ArgumentException e)
            {
                throw new ModuleException(
                    $"The module manifest entry for {module.Implementation} cannot be used: {e.Message}", e);
            }
        }
    }

    /// <summary>
    ///     Finds the module interface a class is registered under: the key other code uses to ask for it.
    /// </summary>
    /// <remarks>
    ///     A class usually implements several interfaces that derive from <see cref="IModule" />, because module
    ///     interfaces inherit from one another (<c>Node : INode</c>, and <c>INode : IComponent</c>). The rule:
    ///     <list type="number">
    ///         <item>
    ///             Ignore every interface that another interface of the class derives from. What is left are
    ///             the most specific ones (<c>INode</c>, not <c>IComponent</c>).
    ///         </item>
    ///         <item>Of those, take the one that carries <see cref="InitializationAttribute" />.</item>
    ///         <item>
    ///             If none carries it and exactly one is left, take that one; it gets the default lifetime.
    ///         </item>
    ///         <item>
    ///             Otherwise the class is ambiguous and this throws. The one exception: when all the candidates
    ///             are <see cref="InitializationMethod.Instanced" />, the choice does not matter (instanced
    ///             modules are found by type, not by key), so the first by name is used.
    ///         </item>
    ///     </list>
    ///     The result does not depend on the order <c>Type.GetInterfaces()</c> returns, which .NET does not
    ///     guarantee.
    /// </remarks>
    /// <returns><c>false</c> if the class implements no module interface at all, or is marked with <see cref="NotAModuleAttribute" />.</returns>
    /// <exception cref="ModuleException">The class is ambiguous (see rule 4).</exception>
    public static bool TryGetParentModule(Type module, out Type parent)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (module.IsDefined(typeof(NotAModuleAttribute), false))
        {
            parent = null;
            return false;
        }

        var interfaces = module.GetInterfaces()
            .Where(candidate => candidate != typeof(IModule) && typeof(IModule).IsAssignableFrom(candidate))
            .ToArray();

        var mostSpecific = interfaces
            .Where(candidate => !interfaces.Any(other => other != candidate && candidate.IsAssignableFrom(other)))
            .OrderBy(TypeNames.Describe, StringComparer.Ordinal)
            .ToArray();

        if (mostSpecific.Length == 0)
        {
            parent = null;
            return false;
        }

        var attributed = mostSpecific.Where(candidate => GetLifetime(candidate) is not null).ToArray();

        if (attributed.Length == 1)
        {
            parent = attributed[0];
        }
        else if (attributed.Length == 0 && mostSpecific.Length == 1)
        {
            parent = mostSpecific[0];
        }
        else if (attributed.Length > 1
                 && attributed.All(candidate => GetLifetime(candidate) == InitializationMethod.Instanced))
        {
            parent = attributed[0];
        }
        else
        {
            var candidates = attributed.Length > 1 ? attributed : mostSpecific;

            throw new ModuleException(
                $"{TypeNames.Describe(module)} implements {candidates.Length} unrelated module interfaces " +
                (attributed.Length > 1
                    ? "that each have an [Initialization] attribute"
                    : "and none of them has an [Initialization] attribute") +
                $": {string.Join(", ", candidates.Select(TypeNames.Describe))}. The module loader registers a " +
                "class under exactly one interface and cannot tell which one is meant. Give the class one module " +
                "interface (it may inherit from the others), or split it into one class per interface.");
        }

        // For an open generic class (Repository<T> : IRepository<T>) reflection reports the interface as
        // IRepository<T>, tied to that class's own T. The registration key is the open definition IRepository<>.
        if (parent.IsGenericType && parent.ContainsGenericParameters)
        {
            parent = parent.GetGenericTypeDefinition();
        }

        return true;
    }

    /// <summary>
    ///     The lifetime declared on a module interface with <see cref="InitializationAttribute" />, or
    ///     <c>null</c> if it has none.
    /// </summary>
    public static InitializationMethod? GetLifetime(Type moduleInterface)
    {
        ArgumentNullException.ThrowIfNull(moduleInterface);

        // The attribute sits on the definition (IRepository<>), also when asked about IRepository<Mesh>.
        var declaration = moduleInterface.IsGenericType ? moduleInterface.GetGenericTypeDefinition() : moduleInterface;

        return declaration.GetCustomAttribute<InitializationAttribute>(false)?.InitializationMethod;
    }

    internal static bool IsModuleClass(Type type)
    {
        return type.IsClass && !type.IsAbstract && typeof(IModule).IsAssignableFrom(type);
    }

    private static IEnumerable<Type> GetModulesFromAssembly(Assembly assembly)
    {
        Type[] types;

        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            // Some types need a DLL that is missing. Keep the ones that did load.
            ConsoleHelper.WriteWarning(
                $"Some types in {assembly.GetName().Name} could not be loaded and are skipped: " +
                $"{e.LoaderExceptions.FirstOrDefault(loader => loader is not null)?.Message}");
            types = e.Types.Where(type => type is not null).ToArray();
        }

        return types.Where(IsModuleClass);
    }

    private static Assembly LoadAssembly(ModulePair module, string relativeTo, Dictionary<string, Assembly> loaded,
        ModuleLoader loader)
    {
        if (string.IsNullOrWhiteSpace(module.AssemblyPath))
        {
            return null;
        }

        var path = ResolvePath(module, relativeTo);

        if (loaded.TryGetValue(path, out var assembly))
        {
            return assembly;
        }

        try
        {
            assembly = loader.Load(path);
        }
        catch (Exception e)
        {
            ConsoleHelper.WriteWarning(
                $"The module manifest points to \"{path}\", which could not be loaded; its modules are skipped. " +
                $"{e.GetType().Name}: {e.Message} Start with --rebuild to refresh the manifest.");
        }

        // A failed load is remembered as null, so the warning is printed once per DLL, not once per module.
        loaded[path] = assembly;
        return assembly;
    }

    private static string ResolvePath(ModulePair module, string relativeTo)
    {
        // Written with '/', but a path written by hand on Windows may use '\'.
        return Path.GetFullPath(module.AssemblyPath.Replace('\\', Path.DirectorySeparatorChar), relativeTo);
    }

    /// <summary>
    ///     Leaves out libraries. A class can only be a module when its DLL references <c>Fluint.Layer</c>, directly or
    ///     through another DLL, so everything else does not have to be loaded to know that it has no modules.
    /// </summary>
    private static IEnumerable<ModuleFile> OnlyModules(IReadOnlyList<ModuleFile> files)
    {
        var relevant = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typeof(IModule).Assembly.GetName().Name };

        while (files.Any(file => relevant.Overlaps(file.References) && relevant.Add(file.Name)))
        {
            // Each round finds DLLs that reference one found in an earlier round.
        }

        return files.Where(file => relevant.Contains(file.Name));
    }

    private static string MakeRelative(string assemblyPath, string relativeTo)
    {
        if (string.IsNullOrEmpty(assemblyPath))
        {
            return assemblyPath;
        }

        var relative = Path.GetRelativePath(relativeTo, assemblyPath);

        // Outside the manifest's folder (or on another drive): keep the absolute path.
        if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
        {
            return assemblyPath;
        }

        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>What makes two manifest entries "the same module": the class and the DLL it is in.</summary>
    private static (string, string) Identity(ModulePair pair)
    {
        return (pair.Implementation, ModuleManifest.SimpleAssemblyName(pair.Assembly).ToUpperInvariant());
    }
}
