//
// LegacyManifest.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Storage;

namespace Fluint.Layer.Runtime;

/// <summary>
///     Fluint used to keep the module list and the user's choices together in <c>moduleManifest.json</c>. This
///     moves the choices to the application database, once per installation.
/// </summary>
internal static class LegacyManifest
{
    /// <summary>Added to the file's name when its choices were taken over. It also marks the import as done.</summary>
    public const string ImportedSuffix = ".imported";

    private static readonly JsonSerializerOptions Options = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static void Import(string path, IModuleOverrides overrides)
    {
        // The old "rebuild" command can still write such a file. After the import nothing reads it any more.
        if (!File.Exists(path) || File.Exists(path + ImportedSuffix))
        {
            return;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllText(path), Options);
            var classes = manifest?.Modules.Where(pair => !pair.Active).Select(pair => pair.Implementation).ToArray() ?? [];
            var assemblies = manifest?.InactiveAssemblies.ToArray() ?? [];

            foreach (var assembly in assemblies)
            {
                overrides.SetAssemblyDisabled(assembly, true);
            }

            foreach (var implementation in classes)
            {
                overrides.SetImplementationDisabled(implementation, true);
            }

            if (assemblies.Length + classes.Length > 0)
            {
                ConsoleHelper.WriteInfo(
                    $"The modules that were switched off in \"{path}\" are now remembered in the application " +
                    $"database: {string.Join(", ", assemblies.Concat(classes))}.");
            }
        }
        catch (JsonException exception)
        {
            ConsoleHelper.WriteWarning(
                $"The old module manifest \"{path}\" is not valid JSON, so modules that were switched off in it are " +
                $"active again. {exception.Message}");
        }

        try
        {
            File.Move(path, path + ImportedSuffix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Then it is imported again next time, which changes nothing.
            ConsoleHelper.WriteWarning($"\"{path}\" could not be renamed. {exception.Message}");
        }
    }
}
