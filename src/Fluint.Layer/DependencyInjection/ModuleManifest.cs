// 
// ModuleManifest.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     The result of scanning the modules folder at startup: every module class, and which of them are switched
///     on. The loader builds its registrations from the active entries only. It is not saved: the DLLs are the
///     truth about what exists, and the application database (<see cref="Storage.IModuleOverrides" />) is the
///     truth about what is switched on.
/// </summary>
/// <remarks>
///     There are two switches, and an entry is used only when both are on:
///     <list type="bullet">
///         <item><see cref="ModulePair.Active" /> on a single entry;</item>
///         <item><see cref="InactiveAssemblies" />, which switches off every entry of a whole DLL by name.</item>
///     </list>
///     Both can be changed from code before the modules are loaded, for this run only.
/// </remarks>
public class ModuleManifest
{
    private readonly List<string> _inactiveAssemblies = [];
    private readonly List<ModulePair> _modules;

    public ModuleManifest(IEnumerable<ModulePair> modules)
    {
        _modules = modules?.ToList() ?? [];
    }

    public IEnumerable<ModulePair> Modules
    {
        get => _modules;
        init => _modules = value?.ToList() ?? [];
    }

    /// <summary>
    ///     Names of assemblies whose modules are all skipped, without the <c>.dll</c> extension
    ///     (for example <c>Fluint.Graphics.API.GL33</c>). Case does not matter.
    /// </summary>
    public IEnumerable<string> InactiveAssemblies
    {
        get => _inactiveAssemblies;
        init
        {
            _inactiveAssemblies.Clear();

            foreach (var name in value ?? [])
            {
                DeactivateAssembly(name);
            }
        }
    }

    /// <summary>The entries the loader will actually use.</summary>
    public IEnumerable<ModulePair> ActiveModules()
    {
        return _modules.Where(IsActive);
    }

    /// <summary>Whether the loader will use <paramref name="pair" />: the entry and its assembly are both switched on.</summary>
    public bool IsActive(ModulePair pair)
    {
        return pair is not null && pair.Active && IsAssemblyActive(pair.Assembly);
    }

    /// <summary>Whether the assembly called <paramref name="assemblyName" /> is switched on.</summary>
    public bool IsAssemblyActive(string assemblyName)
    {
        var simpleName = SimpleAssemblyName(assemblyName);
        return !_inactiveAssemblies.Contains(simpleName, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Switches off every module of one assembly, by name (<c>Fluint.Graphics.API.GL33</c>, with or without
    ///     <c>.dll</c>). The entries keep their own <see cref="ModulePair.Active" /> value, so
    ///     <see cref="ActivateAssembly" /> brings them back exactly as they were.
    /// </summary>
    /// <returns>
    ///     How many entries belong to that assembly. Zero means the name matches nothing in this manifest, which
    ///     is usually a typo.
    /// </returns>
    public int DeactivateAssembly(string assemblyName)
    {
        var simpleName = SimpleAssemblyName(assemblyName);

        if (simpleName.Length == 0)
        {
            return 0;
        }

        if (!_inactiveAssemblies.Contains(simpleName, StringComparer.OrdinalIgnoreCase))
        {
            _inactiveAssemblies.Add(simpleName);
        }

        return CountModulesOf(simpleName);
    }

    /// <summary>Undoes <see cref="DeactivateAssembly" />.</summary>
    /// <returns>How many entries belong to that assembly.</returns>
    public int ActivateAssembly(string assemblyName)
    {
        var simpleName = SimpleAssemblyName(assemblyName);
        _inactiveAssemblies.RemoveAll(name => string.Equals(name, simpleName, StringComparison.OrdinalIgnoreCase));
        return CountModulesOf(simpleName);
    }

    /// <summary>
    ///     Sets <see cref="ModulePair.Active" /> on the entries whose implementation is the class with this full
    ///     name.
    /// </summary>
    /// <returns>How many entries were found.</returns>
    public int SetActive(string implementation, bool active)
    {
        var found = 0;

        for (var index = 0; index < _modules.Count; index++)
        {
            if (!string.Equals(_modules[index].Implementation, implementation, StringComparison.Ordinal))
            {
                continue;
            }

            _modules[index] = _modules[index] with { Active = active };
            found++;
        }

        return found;
    }

    public override string ToString()
    {
        var table = new ConsoleTable();
        table.AddColumn(new[]
            { "Module Interface", "Module Implementation", "Assembly", "Initialization Mode", "Active" });

        var sortedAlphabetically = Modules.OrderBy(module => module.Abstraction, StringComparer.Ordinal);

        foreach (var pair in sortedAlphabetically)
        {
            table.AddRow(pair.Abstraction, pair.Implementation, Path.GetFileName(pair.AssemblyPath),
                LifetimeName(pair.InitializationMethod), IsActive(pair) ? "yes" : "no");
        }

        var stringBuilder = new StringBuilder();
        stringBuilder.AppendLine("Loaded Modules: ");
        stringBuilder.AppendLine(Modules.Count().ToString());
        stringBuilder.AppendLine(table.ToMarkDownString());

        return stringBuilder.ToString();
    }

    /// <summary>
    ///     The name of a lifetime. <c>Enum.ToString()</c> is not used because <c>Transient</c> and <c>Scoped</c>
    ///     share a value, and .NET does not promise which of the two names it prints.
    /// </summary>
    internal static string LifetimeName(InitializationMethod method)
    {
        return method switch
        {
            InitializationMethod.Transient => "Transient",
            InitializationMethod.Singleton => "Singleton",
            InitializationMethod.Instanced => "Instanced",
            _ => ((int)method).ToString()
        };
    }

    /// <summary>
    ///     <c>"Fluint.Jobs.Base, Version=1.0.0.0, Culture=neutral, ..."</c> and <c>"Fluint.Jobs.Base.dll"</c> both
    ///     become <c>"Fluint.Jobs.Base"</c>.
    /// </summary>
    internal static string SimpleAssemblyName(string assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return "";
        }

        var comma = assemblyName.IndexOf(',');
        var name = (comma >= 0 ? assemblyName[..comma] : assemblyName).Trim();

        return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private int CountModulesOf(string simpleAssemblyName)
    {
        return _modules.Count(pair => string.Equals(SimpleAssemblyName(pair.Assembly), simpleAssemblyName,
            StringComparison.OrdinalIgnoreCase));
    }
}
