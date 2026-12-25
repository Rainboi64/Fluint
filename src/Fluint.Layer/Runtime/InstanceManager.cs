using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Modularity;
using Fluint.Layer.Storage;

namespace Fluint.Layer.Runtime;

/// <summary>
///     Loads the modules once, then creates runtimes (an editor, an SDK console, a game) that each get their own
///     <see cref="ModulePacket" />. It owns those packets: killing a runtime disposes its packet.
/// </summary>
/// <remarks>
///     <para>
///         What takes part is decided from two sources: a scan of the modules folder says what exists, and the
///         application database (<see cref="IModuleOverrides" />) says what is switched off and which of two
///         implementations wins.
///     </para>
///     Command-line arguments it understands:
///     <list type="bullet">
///         <item>
///             <c>--disable-module &lt;AssemblyName&gt;</c> (or <c>--disable-module=A,B</c>): skip every module
///             of that DLL for this run only. Nothing is stored.
///         </item>
///         <item><c>--hotswap</c>, <c>--safe-mode</c> and <c>--trial</c>: see <see cref="HotSwapOptions" />.</item>
///         <item>
///             <c>--backend &lt;Name&gt;</c> (or <c>--backend=Name</c>): draw with this graphics backend, for
///             example <c>Metal</c> or <c>Vulkan</c>, instead of the preferred one. For this run only.
///         </item>
///     </list>
/// </remarks>
public class InstanceManager
{
    /// <summary>The folder, next to the executable, that module DLLs are loaded from.</summary>
    public const string ModulesFolderName = "base";

    private const string DisableModuleArgument = "--disable-module";
    private const string BackendArgument = "--backend";

    private readonly string _baseDirectory = AppContext.BaseDirectory;
    private readonly Dictionary<int, IRuntime> _instances = [];
    private readonly StartupManifest _manifest;
    private readonly HotSwapOptions _options;
    private readonly ModuleOverrideSet _overrides = ModuleOverrideSet.Empty;
    private readonly Dictionary<int, ModulePacket> _packets = [];
    private volatile bool _interrupted;
    private readonly List<PosixSignalRegistration> _signals = [];

    /// <param name="manifest">Command-line arguments, the path of an old module manifest and the version text.</param>
    /// <param name="configureModules">
    ///     Called once with the result of the scan, before any DLL of it is turned into registrations. This is
    ///     the place to decide in code which modules take part, for example
    ///     <c>m => m.DeactivateAssembly("Fluint.Graphics.API.GL33")</c>. Changes made here apply to this run and
    ///     are not stored.
    /// </param>
    /// <param name="configureServices">
    ///     Called once, first of all, with a collection that has no modules yet. This is the place to hand over
    ///     an object the host already built, for example
    ///     <c>services => services.AddInstance&lt;IDatabase&gt;(database)</c>. The host keeps owning
    ///     such an object: killing a runtime does not dispose it. See
    ///     <see cref="ModuleCollection.AddInstance(Type, object)" />. If one of them is an
    ///     <see cref="IApplicationStorage" />, the module choices in it are applied.
    /// </param>
    /// <param name="modules">
    ///     Use exactly these modules instead of scanning the modules folder. For programs that embed Fluint, and
    ///     for tests.
    /// </param>
    /// <param name="builtIn">
    ///     Modules that are part of the program itself, besides those in the modules folder. In a page all of them are, so that they are not
    ///     sent twice.
    /// </param>
    public InstanceManager(StartupManifest manifest, Action<ModuleManifest> configureModules = null,
        Action<ModuleCollection> configureServices = null, ModuleManifest modules = null, IReadOnlyCollection<Assembly> builtIn = null)
    {
        _manifest = manifest;
        _options = HotSwapOptions.Parse(manifest.CommandLineArguments);

        // Everything is resolved against the folder the executable is in, never the working directory, so
        // starting Fluint from another folder finds the same modules.
        var modulesFolder = Path.Combine(_baseDirectory, ModulesFolderName);

        // The host's objects come first, because the database among them decides about everything after it.
        Collection = new ModuleCollection();
        configureServices?.Invoke(Collection);
        var storage = Collection.HostInstances.GetValueOrDefault(typeof(IApplicationStorage)) as IApplicationStorage;

        if (_options.SafeMode)
        {
            ConsoleHelper.WriteInfo("Safe mode: stored module choices and swapped modules are ignored in this run.");
        }
        else if (storage is not null)
        {
            _overrides = ReadOverrides(storage.ModuleOverrides);
        }

        Loader = new ModuleLoader(modulesFolder);
        var included = (builtIn ?? []).Select(Loader.Include).ToArray();
        Collection.AddInstance<IModuleSwapper>(new ModuleSwapper(this));
        var swapped = OpenStore(storage);

        if (Store is not null)
        {
            Collection.AddInstance(Store);
        }

        var disabledNow = ParseDisabledModules(manifest.CommandLineArguments ?? []).ToArray();
        Manifest = modules ?? ScanModules(modulesFolder, included, swapped, _overrides.DisabledAssemblies.Concat(disabledNow));

        foreach (var name in _overrides.DisabledAssemblies)
        {
            Manifest.DeactivateAssembly(name);
        }

        foreach (var name in disabledNow)
        {
            if (Manifest.DeactivateAssembly(name) == 0 && Loader.FindShipped(ModuleManifest.SimpleAssemblyName(name)) is null)
            {
                ConsoleHelper.WriteWarning(
                    $"{DisableModuleArgument} {name}: there is no module DLL with that name, so nothing was " +
                    "disabled. Use the DLL name without \".dll\".");
            }
        }

        foreach (var implementation in _overrides.DisabledImplementations)
        {
            Manifest.SetActive(implementation, false);
        }

        configureModules?.Invoke(Manifest);

        // Last, so that a backend switched off by any of the above is not a candidate any more.
        GraphicsBackend = GraphicsBackendSelector.Select(Manifest,
            ParseValues(manifest.CommandLineArguments ?? [], BackendArgument, "a backend name").LastOrDefault(),
            _baseDirectory, Loader);

        foreach (var (abstraction, implementation) in _overrides.PreferredImplementations)
        {
            Collection.Prefer(abstraction, implementation);
        }

        ModulesManager.Register(Manifest, Loader, _baseDirectory, Collection);
        ModulesManager.ReportConflicts(Collection);

        foreach (var (abstraction, implementation) in Collection.UnmetPreferences())
        {
            ConsoleHelper.WriteWarning(
                $"{implementation} was chosen for {abstraction}, but it is not among the loaded modules. Another " +
                "implementation is used.");
        }
    }

    /// <summary>The registrations new packets are built from. A swap replaces it.</summary>
    internal ModuleCollection Collection
    {
        get;
        set;
    }

    internal ModuleLoader Loader
    {
        get;
    }

    internal ModuleManifest Manifest
    {
        get;
    }

    /// <summary>The folder hot swapping works in. Null when it is switched off.</summary>
    internal ModuleStore Store
    {
        get;
        private set;
    }

    internal bool IsTrial => _options.Trial.Count > 0;

    /// <summary>In a trial process: the module being tried.</summary>
    internal string Candidate => _options.Trial[0].Key;

    internal IReadOnlySet<string> DisabledImplementations => _overrides.DisabledImplementations;

    /// <summary>The packets of all living runtimes.</summary>
    internal IReadOnlyCollection<ModulePacket> Packets
    {
        get
        {
            lock (_packets)
            {
                return _packets.Values.ToArray();
            }
        }
    }

    /// <summary>
    ///     The name of the graphics backend in use; null when none is installed.
    /// </summary>
    public string GraphicsBackend
    {
        get;
    }

    public IReadOnlyDictionary<int, IRuntime> Instances => _instances;

    public int CreateInstance<T>() where T : IRuntime, new()
    {
        var instance = new T();
        var id = _instances.Count;
        var packet = Collection.GenerateModulePacket(instance);

        try
        {
            instance.Create(id, _manifest, Manifest, packet, this);
        }
        catch
        {
            // The runtime never came to life, so nobody else will clean up what its packet already built.
            packet.Dispose();
            SuggestSafeMode();
            throw;
        }

        _instances.Add(id, instance);

        lock (_packets)
        {
            _packets.Add(id, packet);
        }

        return instance.Id;
    }

    public void Start(int id)
    {
        try
        {
            _instances[id].Start();
        }
        catch (Exception ex)
        {
            ConsoleHelper.WriteError(ex.Message);
            SuggestSafeMode();
            throw;
        }
    }

    /// <summary>
    ///     Stops a runtime, then disposes its packet: every disposable singleton and instanced module the packet
    ///     built is disposed, newest first. The packet is disposed even if the runtime's own <c>Kill</c> throws.
    ///     Instances the host registered are left alone; the host disposes them after this.
    /// </summary>
    public void Kill(int id)
    {
        try
        {
            _instances[id].Kill();
        }
        finally
        {
            ModulePacket packet;

            lock (_packets)
            {
                _packets.Remove(id, out packet);
            }

            packet?.Dispose();
        }
    }

    public void StartAll()
    {
        foreach (var id in _instances.Keys.ToArray())
        {
            Start(id);
        }
    }

    /// <summary>
    ///     Kills every runtime (see <see cref="Kill" />). A failure in one does not stop the others from being
    ///     killed; the failures are thrown once all of them were attempted. This also records that the program
    ///     ended normally, which makes the module versions in use the last known good ones.
    /// </summary>
    public void KillAll()
    {
        List<Exception> failures = null;

        foreach (var id in _instances.Keys.ToArray())
        {
            try
            {
                Kill(id);
            }
            catch (Exception exception)
            {
                failures ??= [];
                failures.Add(exception);
            }
        }

        EndSession();

        if (failures is null)
        {
            return;
        }

        if (failures.Count == 1)
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        throw new AggregateException("Several runtimes failed while being killed.", failures);
    }

    public override string ToString()
    {
        var builder = new StringBuilder();
        foreach (var instance in _instances)
        {
            builder.AppendLine(instance.ToString());
        }

        return builder.ToString();
    }

    /// <summary>Reads the stored choices. A database that cannot be read must not stop the program.</summary>
    private ModuleOverrideSet ReadOverrides(IModuleOverrides overrides)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_manifest.ModuleManifest) && !IsTrial)
            {
                LegacyManifest.Import(Path.GetFullPath(_manifest.ModuleManifest, _baseDirectory), overrides);
            }

            return overrides.Snapshot();
        }
        catch (Exception exception)
        {
            ConsoleHelper.WriteWarning(
                $"The stored module choices could not be read, so every module is active. {exception.Message}");
            return ModuleOverrideSet.Empty;
        }
    }

    /// <summary>
    ///     Opens the hot swap folder, if one was given, and returns the versions to load instead of the shipped
    ///     DLLs.
    /// </summary>
    private IReadOnlyCollection<KeyValuePair<string, int>> OpenStore(IApplicationStorage storage)
    {
        if (_options.SourceFolder is null)
        {
            return [];
        }

        if (IsTrial)
        {
            Store = ModuleStore.OpenForTrial(_options.SourceFolder);
            return _options.Trial;
        }

        if (storage is null)
        {
            throw new ModuleException(
                $"{HotSwapOptions.HotSwapArgument} needs the application database, which this program does not open.");
        }

        ModuleSession session;

        try
        {
            Store = ModuleStore.Open(_options.SourceFolder, storage.ModuleHistory);
            session = storage.ModuleHistory.BeginSession(Store.SourceFolder);
        }
        catch (Exception exception)
        {
            Store?.Dispose();
            Store = null;
            ConsoleHelper.WriteWarning($"Hot swapping is off in this run. {exception.Message}");
            return [];
        }

        // Closing the terminal window or a normal "kill" is an orderly end. A crash raises none of these, and
        // that is how the next start knows about it. Ctrl+C raises ProcessExit too, but it is what people press
        // when the program hangs, so it does not prove that the swapped modules work.
        _signals.Add(PosixSignalRegistration.Create(PosixSignal.SIGINT, _ => _interrupted = true));
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            if (!_interrupted)
            {
                EndSession();
            }
        };
        _signals.Add(PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => EndSession()));
        _signals.Add(PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => EndSession()));

        ConsoleHelper.WriteInfo(
            $"Hot swapping is on: code from \"{Store.SourceFolder}\" can be built and run with your permissions.");

        if (session.Recovered)
        {
            ConsoleHelper.WriteWarning(
                "Fluint did not end normally after a module was swapped, so it starts with the last set of module " +
                "versions that worked.");
            storage.ModuleHistory.Log("recover", "*", null, true, "back to the last known good set");
        }

        return session.Active.ToArray();
    }

    private ModuleManifest ScanModules(string modulesFolder, IReadOnlyCollection<string> included, IReadOnlyCollection<KeyValuePair<string, int>> swapped,
        IEnumerable<string> disabled)
    {
        var off = new ModuleManifest([]) { InactiveAssemblies = disabled };
        var paths = new List<string>(included);

        if (Directory.Exists(modulesFolder))
        {
            paths.AddRange(Directory.GetFiles(modulesFolder, "*.dll"));
        }
        else if (included.Count == 0)
        {
            ConsoleHelper.WriteWarning(
                $"The modules folder \"{modulesFolder}\" does not exist, so no modules were found.");
        }

        if (swapped.Count > 0)
        {
            // Everything that keeps its shipped DLL first: the swap level depends on who references whom.
            var names = swapped.Select(entry => entry.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Loader.Inspect(paths.Where(path => !names.Contains(Path.GetFileNameWithoutExtension(path))));
        }

        foreach (var (name, version) in swapped)
        {
            if (!off.IsAssemblyActive(name) || LoadStored(name, version) is not { } stored)
            {
                continue;
            }

            paths.RemoveAll(path =>
                string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase));
            paths.Add(stored);
        }

        return ModulesManager.Scan(Loader, paths, off, _baseDirectory);
    }

    /// <summary>Loads a version from the store. Null when it is unusable; then the shipped DLL is used.</summary>
    private string LoadStored(string name, int version)
    {
        LoadedModule module = null;

        try
        {
            var path = Store.GetVersionPath(name, version);
            var file = ModuleFile.Read(path) ?? throw new ModuleException($"\"{path}\" is not a .NET assembly.");
            var (level, reason) = Loader.GetLevel(file);

            if (level != SwapLevel.Live)
            {
                throw new ModuleException($"It cannot be swapped: {reason}.");
            }

            module = Loader.LoadIsolated(file, version, reason);
            ContractCheck.Validate(module.Assembly, path);

            if (file.DefinesComponents)
            {
                ComponentTypes.RegisterAssembly(module.Assembly);
            }

            Loader.Replace(name, module, file);
            return path;
        }
        catch (Exception exception) when (!IsTrial)
        {
            module?.Context?.Unload();
            ConsoleHelper.WriteWarning(
                $"Version {version} of {name} could not be loaded, so the version that came with Fluint is used. " +
                exception.Message);
            Store.History.SetActive(Store.SourceFolder, name, 0);
            Store.History.Log("fall-back", name, version, false, exception.Message);
            return null;
        }
    }

    private void EndSession()
    {
        try
        {
            Store?.EndSession();
        }
        catch (Exception exception)
        {
            ConsoleHelper.WriteWarning($"The module versions in use could not be recorded. {exception.Message}");
        }
    }

    /// <summary>When a stored choice can be the reason for a failed start, says how to start without it.</summary>
    private void SuggestSafeMode()
    {
        var changed = _overrides.DisabledAssemblies.Count > 0
                      || _overrides.DisabledImplementations.Count > 0
                      || Loader.Loaded.Any(module => module.Version > 0);

        if (changed)
        {
            ConsoleHelper.WriteWarning(
                "Some modules are disabled or replaced in this installation. If that is the reason, start with " +
                $"{HotSwapOptions.SafeModeArgument} to ignore those choices.");
        }
    }

    private static IEnumerable<string> ParseDisabledModules(string[] arguments)
    {
        return ParseValues(arguments, DisableModuleArgument, "an assembly name")
            .SelectMany(value =>
                value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    ///     The values given to a command-line option, written as <c>--option value</c> or <c>--option=value</c>.
    /// </summary>
    private static IEnumerable<string> ParseValues(string[] arguments, string option, string expected)
    {
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];

            if (string.Equals(argument, option, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= arguments.Length)
                {
                    ConsoleHelper.WriteWarning($"{option} needs {expected} after it.");
                    yield break;
                }

                yield return arguments[++index];
            }
            else if (argument.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase))
            {
                yield return argument[(option.Length + 1)..];
            }
        }
    }
}
