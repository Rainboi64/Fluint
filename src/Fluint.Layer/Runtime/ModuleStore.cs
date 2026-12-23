//
// ModuleStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Storage;

namespace Fluint.Layer.Runtime;

/// <summary>
///     The one folder hot swapping may touch. Module sources are in <c>&lt;folder&gt;/&lt;Module&gt;/</c>, and
///     every build is kept in <c>&lt;folder&gt;/.fluint/versions/&lt;Module&gt;/&lt;number&gt;/</c>. Which build is in
///     use is recorded in the application database (<see cref="IModuleHistory" />).
/// </summary>
/// <remarks>
///     This class is the gatekeeper for paths: every name and path from outside goes through it, and it refuses
///     anything that would leave the folder, including through a symbolic link. It exists only when
///     <c>--hotswap</c> was given; a module finds it with <c>packet.IsRegistered(typeof(ModuleStore))</c>.
/// </remarks>
public sealed class ModuleStore : IDisposable
{
    private const string DataFolderName = ".fluint";

    private readonly IModuleHistory? _history;
    private readonly FileStream? _lock;
    private bool _ended;

    private ModuleStore(string sourceFolder, IModuleHistory? history, FileStream? fileLock)
    {
        SourceFolder = sourceFolder;
        _history = history;
        _lock = fileLock;
    }

    /// <summary>The configured folder, as an absolute path without symbolic links.</summary>
    public string SourceFolder
    {
        get;
    }

    /// <summary>The durable record of versions. Not available in a trial process.</summary>
    public IModuleHistory History =>
        _history ?? throw new InvalidOperationException("A trial process does not see the module history.");

    /// <summary>Opens the folder for this process and keeps other Fluint processes from swapping in it.</summary>
    /// <exception cref="ModuleException">The folder does not exist or another Fluint is using it.</exception>
    public static ModuleStore Open(string folder, IModuleHistory history)
    {
        var store = OpenForTrial(folder);
        Directory.CreateDirectory(Path.Combine(store.SourceFolder, DataFolderName));

        try
        {
            var fileLock = new FileStream(Path.Combine(store.SourceFolder, DataFolderName, "lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            return new ModuleStore(store.SourceFolder, history, fileLock);
        }
        catch (IOException)
        {
            throw new ModuleException(
                $"Another Fluint is already hot swapping modules in \"{store.SourceFolder}\".");
        }
    }

    /// <summary>Opens the folder for reading only, in the process that tries a new version.</summary>
    public static ModuleStore OpenForTrial(string folder)
    {
        var path = Path.GetFullPath(folder);

        if (!Directory.Exists(path))
        {
            throw new ModuleException($"The modules source folder \"{path}\" does not exist.");
        }

        return new ModuleStore(WithoutLinks(path), null, null);
    }

    /// <summary>The names of the modules that have a source folder.</summary>
    public IReadOnlyList<string> SourceModules()
    {
        return Directory.GetDirectories(SourceFolder)
            .Select(path => Path.GetFileName(path))
            .Where(IsValidName)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The source folder of a module, which does not have to exist.</summary>
    public string GetSourceFolder(string module)
    {
        return Resolve(module, "");
    }

    /// <summary>The absolute path of a file inside a module's source folder.</summary>
    /// <exception cref="ModuleException">The path leaves the module's folder.</exception>
    public string GetSourceFile(string module, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return Resolve(module, relativePath);
    }

    /// <summary>
    ///     Stores a finished build and returns its version number. Building the same source twice gives the same
    ///     bytes, and then the existing number is returned.
    /// </summary>
    /// <param name="module">The module's assembly name.</param>
    /// <param name="files">Relative path to content. Must contain <c>&lt;module&gt;.dll</c>.</param>
    public int AddVersion(string module, IReadOnlyDictionary<string, byte[]> files)
    {
        ValidateName(module);
        var fingerprint = Fingerprint(files);

        // The newest first: after going back to old source, the number it had is found again.
        foreach (var known in History.GetVersions(SourceFolder, module).Reverse())
        {
            if (known.Sha256 == fingerprint && Directory.Exists(VersionFolder(module, known.Version)))
            {
                return known.Version;
            }
        }

        var version = History.AddVersion(SourceFolder, module, fingerprint);
        var folder = VersionFolder(module, version);

        // Left over from another application database: not ours any more.
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        foreach (var (name, content) in files)
        {
            var path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }

        return version;
    }

    /// <summary>
    ///     The files of a stored version, by path. They are what was built: changed files are refused.
    /// </summary>
    /// <exception cref="ModuleException">There is no such version, or its files were changed.</exception>
    public IReadOnlyDictionary<string, byte[]> ReadVersion(string module, int version)
    {
        ValidateName(module);
        var record = History.GetVersions(SourceFolder, module).FirstOrDefault(known => known.Version == version)
                     ?? throw new ModuleException($"{module} has no recorded version {version}.");
        var folder = VersionFolder(module, version);

        if (WithoutLinks(folder) != folder || !Directory.Exists(folder))
        {
            throw new ModuleException($"The files of {module} version {version} are gone. Build the module again.");
        }

        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllBytes);

        return Fingerprint(files) == record.Sha256
            ? files
            : throw new ModuleException(
                $"The files of {module} version {version} were changed after they were built, so they are not " +
                "loaded. Build the module again.");
    }

    /// <summary>
    ///     The DLL of a stored version. In the live process its files are first compared with the fingerprint taken
    ///     when they were built, so what is loaded is exactly what was built and tried.
    /// </summary>
    /// <exception cref="ModuleException">There is no such version, or its files were changed.</exception>
    internal string GetVersionPath(string module, int version)
    {
        ValidateName(module);
        var folder = VersionFolder(module, version);
        var path = Path.Combine(folder, module + ".dll");

        if (WithoutLinks(folder) != folder || !File.Exists(path))
        {
            throw new ModuleException($"{module} has no version {version} in \"{SourceFolder}\".");
        }

        if (_history is not null)
        {
            ReadVersion(module, version);
        }

        return path;
    }

    /// <summary>Records a normal end of the program. Calling it twice does no harm.</summary>
    internal void EndSession()
    {
        if (_ended)
        {
            return;
        }

        _ended = true;
        _history?.EndSession(SourceFolder);
    }

    public void Dispose()
    {
        _lock?.Dispose();
    }

    private string VersionFolder(string module, int version)
    {
        return Path.Combine(SourceFolder, DataFolderName, "versions", module, version.ToString("0000"));
    }

    private string Resolve(string module, string relativePath)
    {
        ValidateName(module);
        var folder = Path.Combine(SourceFolder, module);
        var path = Path.GetFullPath(Path.Combine(folder, relativePath));

        if (path != folder && !path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ModuleException($"\"{relativePath}\" is outside the folder of {module}.");
        }

        if (WithoutLinks(path) != path)
        {
            throw new ModuleException(
                $"\"{path}\" goes through a symbolic link. Hot swapping only works on real files in its own folder.");
        }

        return path;
    }

    private static void ValidateName(string module)
    {
        if (!IsValidName(module))
        {
            throw new ModuleException(
                $"\"{module}\" is not a module name. Use letters, digits and single dots, such as My.Module.");
        }
    }

    private static bool IsValidName(string? module)
    {
        return module is { Length: > 0 and <= 128 }
               && module.Split('.').All(part => part.Length > 0
                                                && (char.IsAsciiLetter(part[0]) || part[0] == '_')
                                                && part.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_'));
    }

    /// <summary>The path with every symbolic link in it followed. Parts that do not exist yet are kept.</summary>
    private static string WithoutLinks(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var result = root;

        foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            result = Path.Combine(result, part);
            var info = new FileInfo(result);

            if (info.LinkTarget is not null)
            {
                result = info.ResolveLinkTarget(true)?.FullName ?? result;
            }
        }

        return result;
    }

    private static string Fingerprint(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var (name, content) in files.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(name.Replace('\\', '/') + "\n"));
            hash.AppendData(SHA256.HashData(content));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
