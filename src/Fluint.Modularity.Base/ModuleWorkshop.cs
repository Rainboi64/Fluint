//
// ModuleWorkshop.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Fluint.Layer.Runtime;
using Fluint.Layer.Storage;

namespace Fluint.Modularity.Base;

/// <summary>The implementation of <see cref="IModuleWorkshop" />.</summary>
/// <remarks>
///     It never touches a path itself: <see cref="ModuleStore" /> turns names into paths and refuses those outside
///     the configured folder.
/// </remarks>
public sealed class ModuleWorkshop : IModuleWorkshop
{
    // Folders inside a module that are not its source.
    private static readonly string[] Ignored = ["bin", "obj"];

    private readonly ModulePacket _packet;
    private readonly ModuleStore? _store;
    private readonly Lock _storing = new();
    private readonly IModuleSwapper _swapper;

    public ModuleWorkshop(ModulePacket packet, IModuleSwapper swapper)
    {
        _packet = packet;
        _swapper = swapper;
        _store = packet.IsRegistered(typeof(ModuleStore)) ? packet.Resolve<ModuleStore>() : null;
    }

    /// <summary>How long a trial may take before it counts as hanging.</summary>
    public TimeSpan TrialTimeout
    {
        get;
        set;
    } = TimeSpan.FromSeconds(60);

    private ModuleStore Store => Enabled
        ? _store!
        : throw new ModuleException(
            $"Hot swapping is off. Start Fluint with {HotSwapOptions.HotSwapArgument} <folder> to allow building and " +
            "swapping modules from that folder.");

    public bool Enabled => _swapper.Enabled;

    public string SourceFolder => Store.SourceFolder;

    public IReadOnlyList<string> SourceModules => Store.SourceModules();

    public string Create(string module)
    {
        var folder = Store.GetSourceFolder(module);

        if (Directory.Exists(folder))
        {
            throw new ModuleException($"{module} already exists.");
        }

        // Its own command and its own test would be confused with the existing module's.
        if (_swapper.Modules.Any(known => string.Equals(known.Name, module, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ModuleException($"{module} is the name of a module that came with Fluint.");
        }

        ModuleTemplate.Write(module, folder);
        Store.History.Log("create", module, null, true, null);
        return folder;
    }

    public IReadOnlyList<string> ListFiles(string module)
    {
        var folder = ExistingFolder(module);
        var files = new List<string>();
        Collect(new DirectoryInfo(folder));
        return files;

        void Collect(DirectoryInfo directory)
        {
            // Links are left out here as well: the compiler takes its list of files from this method.
            files.AddRange(directory.GetFiles()
                .Where(file => file.LinkTarget is null && !file.Name.StartsWith('.'))
                .Select(file => Path.GetRelativePath(folder, file.FullName).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));

            foreach (var child in directory.GetDirectories().OrderBy(child => child.Name, StringComparer.Ordinal))
            {
                if (child.LinkTarget is null && !child.Name.StartsWith('.') && !Ignored.Contains(child.Name))
                {
                    Collect(child);
                }
            }
        }
    }

    public string ReadFile(string module, string path)
    {
        ExistingFolder(module);
        var file = Store.GetSourceFile(module, path);
        return File.Exists(file) ? File.ReadAllText(file) : throw new ModuleException($"{module} has no file \"{path}\".");
    }

    public void WriteFile(string module, string path, string content)
    {
        ExistingFolder(module);
        var file = Store.GetSourceFile(module, path);

        if (Directory.Exists(file))
        {
            throw new ModuleException($"\"{path}\" is a folder.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        Store.History.Log("write", module, null, true, path);
    }

    public BuildReport Build(string module, CancellationToken cancellation = default)
    {
        var started = Stopwatch.GetTimestamp();
        var folder = ExistingFolder(module);
        var sources = ListFiles(module)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToArray();
        var diagnostics = new List<BuildDiagnostic>();
        var files = ModuleCompiler.Compile(module, folder, sources, diagnostics, cancellation);
        int? version = null;

        if (files is not null)
        {
            lock (_storing)
            {
                version = Store.AddVersion(module, files);
            }
        }

        var report = new BuildReport(module, version, diagnostics, Stopwatch.GetElapsedTime(started));
        Store.History.Log("build", module, version, report.Succeeded,
            diagnostics.FirstOrDefault(diagnostic => diagnostic.IsError)?.ToString());
        return report;
    }

    public TrialReport Test(string module, int version, CancellationToken cancellation = default)
    {
        FindVersion(module, version);

        // The candidate meets the same neighbours it will meet here: the other swapped modules in their current
        // version, and the same modules switched off.
        var others = _swapper.Modules
            .Where(other => other.Version > 0 && !string.Equals(other.Name, module, StringComparison.OrdinalIgnoreCase))
            .Select(other => KeyValuePair.Create(other.Name, other.Version));
        var disabled = _packet.CurrentRuntime?.ModuleManifest?.InactiveAssemblies.ToArray() ?? [];

        var report = TrialProcess.Run(Store.SourceFolder, [KeyValuePair.Create(module, version), .. others], disabled,
            TrialTimeout, cancellation);

        Store.History.SetTested(Store.SourceFolder, module, version, report.Passed);
        Store.History.Log("test", module, version, report.Passed,
            report.Problems.Concat(report.Tests.Select(test => test.Error)).FirstOrDefault(problem => problem is not null));
        return report;
    }

    public SwapReport Swap(string module, int version)
    {
        if (version != 0 && FindVersion(module, version).Tested != true)
        {
            throw new ModuleException(
                $"Version {version} of {module} has not passed its test in a separate process, so it is not swapped in.");
        }

        return _swapper.Swap(module, version);
    }

    public UpdateReport Update(string module, CancellationToken cancellation = default)
    {
        var build = Build(module, cancellation);

        if (build.Version is not { } version)
        {
            return new UpdateReport(build, null, null);
        }

        var trial = Test(module, version, cancellation);
        return new UpdateReport(build, trial, trial.Passed ? Swap(module, version) : null);
    }

    public SwapReport RollBack(string module)
    {
        var current = _swapper.Modules
            .FirstOrDefault(known => string.Equals(known.Name, module, StringComparison.OrdinalIgnoreCase))?.Version ?? 0;

        if (current == 0)
        {
            throw new ModuleException($"{module} was not swapped, so there is nothing to go back to.");
        }

        var previous = GetVersions(module)
            .LastOrDefault(known => known.Version < current && known.Tested == true)?.Version ?? 0;
        return _swapper.Swap(module, previous);
    }

    public IReadOnlyList<ModuleVersionRecord> GetVersions(string module)
    {
        return Store.History.GetVersions(Store.SourceFolder, module);
    }

    public IReadOnlyList<ModuleLogEntry> GetLog(int count)
    {
        return Store.History.GetLog(count);
    }

    public IDisposable Watch(string module, Action<UpdateReport> onUpdated)
    {
        ArgumentNullException.ThrowIfNull(onUpdated);
        return new SourceWatcher(ExistingFolder(module), cancellation => onUpdated(TryUpdate(module, cancellation)));
    }

    private UpdateReport TryUpdate(string module, CancellationToken cancellation)
    {
        try
        {
            return Update(module, cancellation);
        }
        catch (Exception exception) when (exception is ModuleException or IOException or UnauthorizedAccessException)
        {
            return new UpdateReport(new BuildReport(module, null,
                [new BuildDiagnostic(true, "", 0, 0, "FLUINT1004", exception.Message)], TimeSpan.Zero), null, null);
        }
    }

    private ModuleVersionRecord FindVersion(string module, int version)
    {
        return GetVersions(module).FirstOrDefault(known => known.Version == version)
               ?? throw new ModuleException($"{module} has no version {version}.");
    }

    private string ExistingFolder(string module)
    {
        var folder = Store.GetSourceFolder(module);
        return Directory.Exists(folder)
            ? folder
            : throw new ModuleException($"There is no module called {module} in \"{Store.SourceFolder}\".");
    }
}
