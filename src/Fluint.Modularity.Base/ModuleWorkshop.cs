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
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Localization;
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

    // Where a version keeps the source it was built from, so that a later one can be compared with it.
    private const string SourcePrefix = "source/";

    private readonly IApprovalRequests? _approvals;
    private readonly ModulePacket _packet;
    private readonly ModuleStore? _store;
    private readonly Lock _storing = new();
    private readonly IModuleSwapper _swapper;
    private readonly ILocalizationManager? _texts;
    private readonly Dictionary<string, int> _watched = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="packet">For the store, which is only there with <c>--hotswap</c>.</param>
    /// <param name="swapper">Does the swapping.</param>
    /// <param name="approvals">Asks the person. Without it, nothing can be asked.</param>
    /// <param name="texts">The words of the question. Without it they are English.</param>
    public ModuleWorkshop(ModulePacket packet, IModuleSwapper swapper, IApprovalRequests? approvals = null, ILocalizationManager? texts = null)
    {
        _approvals = approvals;
        _texts = texts;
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

        // Every save of a watched module runs its code, and nobody would be asked.
        lock (_watched)
        {
            if (IsAgent && _watched.ContainsKey(module))
            {
                throw new ModuleException(
                    $"The person runs {module} on every save at the moment, so an agent cannot change it. They can end that with module-watch.");
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        Store.History.Log("write", module, null, true, path);
    }

    public BuildReport Build(string module, CancellationToken cancellation = default)
    {
        var started = Stopwatch.GetTimestamp();
        var folder = ExistingFolder(module);
        var sources = ReadSources(module);
        var diagnostics = new List<BuildDiagnostic>();
        var files = ModuleCompiler.Compile(module, folder, sources, diagnostics, cancellation);
        int? version = null;

        if (files is not null)
        {
            foreach (var (path, content) in sources)
            {
                files[SourcePrefix + path] = content;
            }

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
        // The test process has no history to compare the files with, and testing runs them.
        Store.ReadVersion(module, version);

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

    public ApprovalRequest AskToUpdate(string module, int version, string words)
    {
        var wanted = FindVersion(module, version);
        var approvals = _approvals ?? throw new ModuleException("This program has no way to ask the person.");
        var files = Store.ReadVersion(module, version);
        var current = CurrentVersion(module);

        if (current == version)
        {
            throw new ModuleException($"{module} already runs version {version}.");
        }

        CheckSourceIs(files, module, version);

        var context = CommandContext.Current;
        var caller = context?.Caller ?? CommandCaller.Console;
        var before = current is > 0 ? SourcesOf(Store.ReadVersion(module, current.Value), module) : [];
        var question = new ApprovalQuestion
        {
            Kind = "module",
            Subject = module,
            AskedBy = Short(caller.Name, 60),
            Words = Short(words, 300),
            Facts = current switch
            {
                null => string.Format(Text("approval.module.new", "A new module, version {0}."), version),
                0 => string.Format(Text("approval.module.replaces_shipped", "Version {0}. It replaces the one that came with Fluint, " +
                                                                          "whose source is not here, so everything counts as new."), version),
                // Built before versions kept their source.
                _ when before.Count == 0 => string.Format(Text("approval.module.replaces_unknown", "Version {0}. It replaces version {1}, " +
                                                              "whose source was not kept, so everything counts as new."), version, current),
                _ => string.Format(Text("approval.module.replaces", "Version {0}. It replaces version {1}, which is in use."), version, current)
            },
            Warning = Text("approval.module.warning", "This is real code. It runs on this computer with all of your permissions: it can read, " +
                                                    "change and delete your files. Fluint cannot check what it does. Allow it only if you " +
                                                    "would also run it as a program."),
            Changes = TextDiff.Compare(before, SourcesOf(files, module))
        };

        Store.History.Log("ask", module, version, true, question.Words);
        return approvals.Ask(question, () =>
        {
            Store.History.Log("allow", module, version, true, "by the person at the window");

            // For the log: the agent is still the one whose version this is.
            using (CommandContext.Enter(context))
            {
                return UpdateAsAsked(module, wanted, current);
            }
        });
    }

    // Runs after the person said yes, which can be long after the question was asked.
    private ApprovalOutcome UpdateAsAsked(string module, ModuleVersionRecord wanted, int? current)
    {
        if (FindVersion(module, wanted.Version).Sha256 != wanted.Sha256)
        {
            throw new ModuleException($"Version {wanted.Version} is not the one that was asked about any more. Nothing was run; ask again.");
        }

        if (CurrentVersion(module) != current)
        {
            throw new ModuleException($"Another version of {module} was swapped in since the question was asked. Nothing was run; ask again.");
        }

        CheckSourceIs(Store.ReadVersion(module, wanted.Version), module, wanted.Version);
        var trial = Test(module, wanted.Version);

        if (!trial.Passed)
        {
            return new ApprovalOutcome(false, $"{trial}\nIt was not swapped in. What was running before still is.");
        }

        var swap = Swap(module, wanted.Version);
        return new ApprovalOutcome(swap.Succeeded, $"{trial}\n{swap}", swap.Succeeded ? TakeBack : null);

        // To exactly what was there before. RollBack goes to the last tested version, which nobody may have allowed.
        ApprovalOutcome TakeBack()
        {
            if (CurrentVersion(module) != wanted.Version)
            {
                throw new ModuleException($"{module} does not run version {wanted.Version} any more, so there is nothing to undo.");
            }

            var back = _swapper.Swap(module, current ?? 0);
            return new ApprovalOutcome(back.Succeeded, back.ToString());
        }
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
        var watcher = new SourceWatcher(ExistingFolder(module), cancellation => onUpdated(TryUpdate(module, cancellation)));

        lock (_watched)
        {
            _watched[module] = _watched.GetValueOrDefault(module) + 1;
        }

        return new Watched(() =>
        {
            watcher.Dispose();

            lock (_watched)
            {
                if (--_watched[module] == 0)
                {
                    _watched.Remove(module);
                }
            }
        });
    }

    private static bool IsAgent => CommandContext.Current is { Caller.Kind: CommandCallerKind.Agent };

    private string Text(string name, string english)
    {
        return _texts?.Fetch(name, english) ?? english;
    }

    /// <summary>One line of a stranger's words, without characters that hide or rearrange it.</summary>
    private static string Short(string? text, int length)
    {
        var line = TextDiff.Visible(string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        return line.Length <= length ? line : line[..length] + "...";
    }

    /// <summary>The files a build reads as text: the code and the project file.</summary>
    private Dictionary<string, byte[]> ReadSources(string module)
    {
        return ListFiles(module).Where(path => ModuleCompiler.IsCode(path) || path == module + ".csproj")
            .ToDictionary(path => path, path => File.ReadAllBytes(Store.GetSourceFile(module, path)));
    }

    /// <summary>What a version was made from: its source, and the libraries that came with it.</summary>
    private static Dictionary<string, byte[]> SourcesOf(IReadOnlyDictionary<string, byte[]> version, string module)
    {
        var sources = version.Where(file => file.Key.StartsWith(SourcePrefix, StringComparison.Ordinal))
            .ToDictionary(file => file.Key[SourcePrefix.Length..], file => file.Value);

        foreach (var (path, content) in version)
        {
            if (sources.Count > 0 && !path.StartsWith(SourcePrefix, StringComparison.Ordinal) && path != module + ".dll" && path != module + ".pdb")
            {
                sources[$"lib/{path}"] = content;
            }
        }

        return sources;
    }

    private void CheckSourceIs(IReadOnlyDictionary<string, byte[]> version, string module, int number)
    {
        var now = ReadSources(module);
        foreach (var library in ModuleCompiler.FindLibraries(ExistingFolder(module)))
        {
            now[$"lib/{Path.GetFileName(library)}"] = File.ReadAllBytes(library);
        }

        var built = SourcesOf(version, module);
        if (now.Count != built.Count || now.Any(file => !built.TryGetValue(file.Key, out var content) || !content.AsSpan().SequenceEqual(file.Value)))
        {
            throw new ModuleException(
                $"The source of {module} is not what version {number} was built from. Nothing was run; build it again and ask for the new version.");
        }
    }

    /// <summary>Null when no such module is loaded, 0 for the one that came with Fluint.</summary>
    private int? CurrentVersion(string module)
    {
        return _swapper.Modules.FirstOrDefault(known => string.Equals(known.Name, module, StringComparison.OrdinalIgnoreCase))?.Version;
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

    private sealed class Watched(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose()
        {
            Interlocked.Exchange(ref _end, null)?.Invoke();
        }
    }
}
