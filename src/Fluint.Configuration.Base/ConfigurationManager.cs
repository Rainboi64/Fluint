﻿//
// ConfigurationManager.cs
//
// Copyright (C) 2022 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Miscellaneous;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace Fluint.Configuration.Base;

/// <summary>
///     Settings a person edits by hand (key bindings, window options), one JSON file per configuration
///     class under <c>configs/</c> next to the executable. State the program writes for itself does not belong
///     here; it goes to the application database (<c>Fluint.Layer.Storage</c>).
/// </summary>
/// <remarks>
///     Each file is read once and the object is kept, so every caller of <see cref="Get{T}" /> shares one
///     instance. A change to that object reaches the file when <see cref="Add" /> or <see cref="Save" /> is
///     called. A file edited while the program runs is picked up at the next start.
/// </remarks>
public class ConfigurationManager : IConfigurationManager
{
    private const string RootFolderName = "configs";

    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        Formatting = Formatting.Indented,
        Converters = { new StringEnumConverter() }
    };

    // Type -> the one instance handed to everybody. Guarded by _gate.
    private readonly Dictionary<Type, IConfiguration> _configs = [];

    // The UI thread and the console thread both come through here. One lock around the cache and the files
    // keeps two threads from loading the same type twice or writing the same file at the same moment.
    private readonly Lock _gate = new();

    private readonly ModulePacket _packet;
    private readonly string _rootDirectory;
    private readonly Action<string> _warn;

    // Warnings found while _gate is held. They are reported after it is released: reporting goes through the
    // logger, the logger comes from the container, and the container has locks of its own. Calling out of this
    // class while holding _gate is how two threads end up waiting for each other forever (a deadlock).
    private readonly List<string> _pendingWarnings = [];

    // The container builds modules through their first public constructor, so this stays the only public one.
    public ConfigurationManager(ModulePacket packet) : this(DefaultRootDirectory, null)
    {
        _packet = packet;
    }

    /// <summary>
    ///     For tests: any folder, and a place to collect warnings.
    /// </summary>
    internal ConfigurationManager(string rootDirectory, Action<string> warn)
    {
        _rootDirectory = Path.GetFullPath(rootDirectory);
        _warn = warn ?? WarnThroughLogger;
    }

    /// <summary>
    ///     <c>configs</c> next to the executable. The old <c>./configs</c> meant "in whatever folder the
    ///     program was started from", so starting Fluint from another folder silently created a second,
    ///     empty set of settings.
    /// </summary>
    internal static string DefaultRootDirectory => Path.Combine(AppContext.BaseDirectory, RootFolderName);

    public T Get<T>() where T : IConfiguration
    {
        var type = typeof(T);
        T result;
        string[] warnings;

        lock (_gate)
        {
            if (_configs.TryGetValue(type, out var cached))
            {
                return (T)cached;
            }

            var path = GetFilePath(type);
            TakeOver(type, path);
            var loaded = TryLoad(type, path, out var mayWriteDefaults);

            if (loaded is null)
            {
                loaded = Activator.CreateInstance<T>();

                if (mayWriteDefaults)
                {
                    // Writing the defaults gives the user a file to edit. Failing to (a read-only folder,
                    // a full disk) is not a reason to refuse to start: the defaults still work from memory.
                    try
                    {
                        WriteFile(loaded, path);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        _pendingWarnings.Add(
                            $"Could not write default settings to '{path}': {exception.Message}");
                    }
                }
            }

            _configs[type] = loaded;
            result = (T)loaded;

            warnings = _pendingWarnings.ToArray();
            _pendingWarnings.Clear();
        }

        foreach (var warning in warnings)
        {
            _warn(warning);
        }

        return result;
    }

    public void Add(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var type = configuration.GetType();

        lock (_gate)
        {
            WriteFile(configuration, GetFilePath(type));
            _configs[type] = configuration;
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            foreach (var (type, configuration) in _configs)
            {
                WriteFile(configuration, GetFilePath(type));
            }
        }
    }

    public bool Contains<T>() where T : IConfiguration
    {
        lock (_gate)
        {
            return _configs.ContainsKey(typeof(T)) || File.Exists(GetFilePath(typeof(T)));
        }
    }

    /// <summary>Gives the file of a class that was called something else before its new name.</summary>
    private void TakeOver(Type type, string path)
    {
        if (AttributeOf(type)?.FormerName is not { Length: > 0 } former || File.Exists(path))
        {
            return;
        }

        var before = Path.Combine(Path.GetDirectoryName(path)!, $"{former}.json");
        if (!File.Exists(before))
        {
            return;
        }

        try
        {
            File.Move(before, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _pendingWarnings.Add($"The settings in '{before}' could not be moved to '{path}': {exception.Message}");
        }
    }

    private static ConfigurationAttribute AttributeOf(Type type)
    {
        return type.GetCustomAttributes(false).OfType<ConfigurationAttribute>().FirstOrDefault();
    }

    /// <summary>
    ///     Reads a settings file. Returns null when there is nothing usable, and says through
    ///     <paramref name="mayWriteDefaults" /> whether the path is free for a fresh file.
    /// </summary>
    private IConfiguration TryLoad(Type type, string path, out bool mayWriteDefaults)
    {
        mayWriteDefaults = true;

        if (!File.Exists(path))
        {
            return null;
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The file is there but cannot be read right now (locked by an editor, no permission). It may be
            // perfectly good, so it must not be replaced.
            _pendingWarnings.Add($"Could not read settings file '{path}', using defaults for this run: {exception.Message}");
            mayWriteDefaults = false;
            return null;
        }

        string problem;
        try
        {
            // An empty file, or one holding the word null, deserialises to null without an error.
            if (JsonConvert.DeserializeObject(json, type, JsonSettings) is IConfiguration configuration)
            {
                return configuration;
            }

            problem = "it is empty";
        }
        catch (JsonException exception)
        {
            problem = exception.Message;
        }

        // The user may have spent an evening on this file and made one typo. Keep it where they can find it.
        var aside = Path.Combine(
            Path.GetDirectoryName(path)!,
            $"{type.Name}.corrupt-{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.json");

        try
        {
            File.Move(path, aside, overwrite: true);
            _pendingWarnings.Add($"Settings file '{path}' could not be read ({problem}). " +
                                 $"It was kept as '{aside}' and the defaults are used instead.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _pendingWarnings.Add(
                $"Settings file '{path}' could not be read ({problem}) and could not be moved aside " +
                $"({exception.Message}). The defaults are used for this run and the file is left as it is.");
            mayWriteDefaults = false;
        }

        return null;
    }

    /// <summary>
    ///     Replaces a file in one step ("atomic replace"): the new content goes to a temporary file in the same
    ///     folder, is forced onto the disk, and is then renamed over the real file. A rename either happens
    ///     completely or not at all, so at every moment the real name points at a whole file: the old one or
    ///     the new one. Writing straight into the real file empties it first, and a crash at that point leaves
    ///     half a file, which is what used to break the next start.
    /// </summary>
    private static void WriteFile(IConfiguration configuration, string path)
    {
        // Serialise before touching the disk: if this throws, no file has changed.
        WriteFile(JsonConvert.SerializeObject(configuration, JsonSettings), path);
    }

    /// <inheritdoc cref="WriteFile(IConfiguration, string)" />
    internal static void WriteFile(string json, string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        // Same folder as the target, because a rename is only atomic within one file system.
        var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                // Without this the rename can reach the disk before the content does, and a power cut would
                // leave the real name pointing at an empty file.
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Nothing more to do; the original error is the one worth reporting.
            }

            throw;
        }
    }

    private string GetFilePath(Type type)
    {
        var location = AttributeOf(type)?.Location;
        return Path.Combine(_rootDirectory, location ?? string.Empty, $"{type.Name}.json");
    }

    private void WarnThroughLogger(string message)
    {
        // The logger is a module like this one. It may be missing, or be in the middle of being built by the
        // very call that led here. The console is always there.
        ILogger logger = null;
        try
        {
            if (_packet is not null && _packet.IsRegistered(typeof(ILogger)))
            {
                logger = _packet.GetSingleton<ILogger>();
            }
        }
        catch (Exception exception) when (exception is ModuleException or ObjectDisposedException)
        {
        }

        if (logger is not null)
        {
            logger.Warning("{0}", message);
        }
        else
        {
            ConsoleHelper.WriteWarning(message);
        }
    }
}
