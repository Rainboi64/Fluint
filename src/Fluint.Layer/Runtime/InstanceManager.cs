using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Layer.Runtime;

/// <summary>
///     Loads the modules once, then creates runtimes (an editor, an SDK console, a game) that each get their own
///     <see cref="ModulePacket" />. It owns those packets: killing a runtime disposes its packet.
/// </summary>
/// <remarks>
///     Command-line arguments it understands:
///     <list type="bullet">
///         <item><c>--rebuild</c>: scan the modules folder again and rewrite the module manifest.</item>
///         <item>
///             <c>--disable-module &lt;AssemblyName&gt;</c> (or <c>--disable-module=A,B</c>): skip every module
///             of that DLL for this run only. The manifest file is not changed.
///         </item>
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

    /// <summary>The manifest file name used when the startup manifest does not name one.</summary>
    public const string DefaultManifestFileName = "moduleManifest.json";

    private const string RebuildArgument = "--rebuild";
    private const string DisableModuleArgument = "--disable-module";
    private const string BackendArgument = "--backend";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly ModuleCollection _collection;
    private readonly Dictionary<int, IRuntime> _instances = [];
    private readonly StartupManifest _manifest;
    private readonly ModuleManifest _moduleManifest;
    private readonly Dictionary<int, ModulePacket> _packets = [];

    /// <param name="manifest">Command-line arguments, the path of the module manifest and the version text.</param>
    /// <param name="configureModules">
    ///     Called once with the module manifest after it was read or rebuilt and before any DLL of it is turned
    ///     into registrations. This is the place to decide in code which modules take part, for example
    ///     <c>m => m.DeactivateAssembly("Fluint.Graphics.API.GL33")</c>. Changes made here apply to this run and
    ///     are not written to the manifest file.
    /// </param>
    /// <param name="configureServices">
    ///     Called once with the registrations after the modules were registered and before any runtime (and so
    ///     any packet) exists. This is the place to hand the modules an object the host already built, for
    ///     example <c>services => services.AddInstance&lt;IDatabase&gt;(database)</c>. The host keeps owning
    ///     such an object: killing a runtime does not dispose it. See
    ///     <see cref="ModuleCollection.AddInstance(Type, object)" />.
    /// </param>
    public InstanceManager(StartupManifest manifest, Action<ModuleManifest> configureModules = null,
        Action<ModuleCollection> configureServices = null)
    {
        _manifest = manifest;

        // Everything is resolved against the folder the executable is in, never the working directory, so
        // starting Fluint from another folder finds the same modules and the same manifest.
        var baseDirectory = AppContext.BaseDirectory;
        var arguments = manifest.CommandLineArguments ?? [];

        var manifestPath = string.IsNullOrWhiteSpace(manifest.ModuleManifest)
            ? Path.Combine(baseDirectory, DefaultManifestFileName)
            : Path.GetFullPath(manifest.ModuleManifest, baseDirectory);

        var manifestFolder = Path.GetDirectoryName(manifestPath) ?? baseDirectory;
        var modulesFolder = Path.Combine(baseDirectory, ModulesFolderName);

        var rebuild = arguments.Any(x => string.Equals(x, RebuildArgument, StringComparison.OrdinalIgnoreCase));
        var exists = File.Exists(manifestPath);

        if (exists && !rebuild)
        {
            _moduleManifest = ReadManifest(manifestPath)
                              ?? throw new ModuleException(
                                  $"The module manifest \"{manifestPath}\" is empty. Delete it or start with " +
                                  $"{RebuildArgument} to create it again.");
        }
        else
        {
            ConsoleHelper.WriteInfo(exists
                ? $"rebuilding \"{manifestPath}\" from \"{modulesFolder}\""
                : $"The module manifest \"{manifestPath}\" wasn't found, creating it from \"{modulesFolder}\"");

            _moduleManifest = ModulesManager.GenerateManifest(modulesFolder, ReadPreviousManifest(manifestPath),
                manifestFolder);

            WriteManifest(manifestPath, _moduleManifest);
        }

        foreach (var assemblyName in ParseDisabledModules(arguments))
        {
            if (_moduleManifest.DeactivateAssembly(assemblyName) == 0)
            {
                ConsoleHelper.WriteWarning(
                    $"{DisableModuleArgument} {assemblyName}: no module in the manifest comes from an assembly " +
                    "with that name, so nothing was disabled. Use the DLL name without \".dll\".");
            }
        }

        configureModules?.Invoke(_moduleManifest);

        ModuleNativeLibraries.Register(modulesFolder);

        // Last, so that a backend switched off by any of the above is not a candidate any more.
        GraphicsBackend = GraphicsBackendSelector.Select(_moduleManifest,
            ParseValues(arguments, BackendArgument, "a backend name").LastOrDefault(), manifestFolder);

        _collection = ModulesManager.LoadManifest(_moduleManifest, manifestFolder, configureServices);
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
        var packet = _collection.GenerateModulePacket(instance);

        try
        {
            instance.Create(id, _manifest, _moduleManifest, packet, this);
        }
        catch
        {
            // The runtime never came to life, so nobody else will clean up what its packet already built.
            packet.Dispose();
            throw;
        }

        _instances.Add(id, instance);
        _packets.Add(id, packet);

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
            if (_packets.TryGetValue(id, out var packet))
            {
                packet.Dispose();
            }
        }
    }

    public void StartAll()
    {
        foreach (var instance in _instances.Values)
        {
            instance.Start();
        }
    }

    /// <summary>
    ///     Kills every runtime (see <see cref="Kill" />). A failure in one does not stop the others from being
    ///     killed; the failures are thrown once all of them were attempted.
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

    private static ModuleManifest ReadManifest(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllText(path), ReadOptions);
        }
        catch (JsonException e)
        {
            throw new ModuleException(
                $"The module manifest \"{path}\" is not valid JSON: {e.Message} Fix the file, or delete it to have " +
                "it created again.", e);
        }
    }

    /// <summary>
    ///     The manifest that a rebuild is about to replace, so the choices made in it (deactivated modules and
    ///     assemblies) can be carried over. A missing or unreadable file just means there is nothing to carry.
    /// </summary>
    private static ModuleManifest ReadPreviousManifest(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllText(path), ReadOptions);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            ConsoleHelper.WriteWarning(
                $"The previous module manifest \"{path}\" could not be read, so modules that were deactivated " +
                $"in it are active again. {e.Message}");
            return null;
        }
    }

    private static void WriteManifest(string path, ModuleManifest moduleManifest)
    {
        try
        {
            // Written synchronously: the file is complete before anything else happens. The old code started an
            // asynchronous write and never waited for it, so errors were lost and the process could exit (or
            // read the file back) while it was half written.
            File.WriteAllText(path, JsonSerializer.Serialize(moduleManifest, WriteOptions));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The manifest is a cache of the scan. Without it the next start simply scans again.
            ConsoleHelper.WriteWarning(
                $"Could not save the module manifest to \"{path}\": {e.Message} Fluint will scan the modules " +
                "folder again on the next start.");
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
