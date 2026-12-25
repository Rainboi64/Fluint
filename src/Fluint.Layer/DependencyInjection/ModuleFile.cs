//
// ModuleFile.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Modularity;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     What the loader needs to know about a DLL before loading it, read from the file's metadata tables. No
///     code of the DLL runs, and nothing is loaded that could not be unloaded again.
/// </summary>
internal sealed record ModuleFile(
    string Name,
    string Path,
    IReadOnlySet<string> References,
    SwapLevel? DeclaredLevel,
    string? DeclaredReason,
    bool DefinesComponents)
{
    /// <summary>Reads a file. Null when it is not a .NET assembly (a native library that ends in .dll).</summary>
    public static ModuleFile? Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream, path);
    }

    public static ModuleFile? Read(Stream stream, string path)
    {
        try
        {
            using var file = new PEReader(stream, PEStreamOptions.LeaveOpen);

            if (!file.HasMetadata)
            {
                return null;
            }

            var metadata = file.GetMetadataReader();

            if (!metadata.IsAssembly)
            {
                return null;
            }

            var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var handle in metadata.AssemblyReferences)
            {
                references.Add(metadata.GetString(metadata.GetAssemblyReference(handle).Name));
            }

            var definition = metadata.GetAssemblyDefinition();
            var (level, reason) = ReadLevel(metadata, definition);

            return new ModuleFile(metadata.GetString(definition.Name), path, references, level, reason,
                UsesComponentAttribute(metadata));
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    /// <summary>The same about code that is part of the program and is in no file.</summary>
    public static ModuleFile Of(Assembly assembly, string path)
    {
        var swap = assembly.GetCustomAttribute<ModuleSwapAttribute>();
        return new ModuleFile(assembly.GetName().Name!, path, assembly.GetReferencedAssemblies().Select(reference => reference.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase),
            swap?.Level, swap?.Reason, true);
    }

    /// <summary>Whether the DLL carries an assembly attribute of one of these types.</summary>
    public static bool HasAttribute(string path, params Type[] attributes)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var file = new PEReader(stream);

            if (!file.HasMetadata || file.GetMetadataReader() is not { IsAssembly: true } metadata)
            {
                return false;
            }

            return metadata.GetAssemblyDefinition().GetCustomAttributes()
                .Select(handle => metadata.GetCustomAttribute(handle).Constructor)
                .Where(constructor => constructor.Kind == HandleKind.MemberReference)
                .Select(constructor => metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent)
                .Any(parent => parent.Kind == HandleKind.TypeReference
                               && attributes.Any(type => Is(metadata, (TypeReferenceHandle)parent, type)));
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException)
        {
            return false;
        }
    }

    private static (SwapLevel?, string?) ReadLevel(MetadataReader metadata, AssemblyDefinition assembly)
    {
        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);

            if (attribute.Constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }

            var parent = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;

            if (parent.Kind != HandleKind.TypeReference
                || !Is(metadata, (TypeReferenceHandle)parent, typeof(ModuleSwapAttribute)))
            {
                continue;
            }

            // The value of an attribute is a small binary record: a 2-byte marker, then the constructor
            // arguments in order. Here that is the enum (4 bytes) and the text.
            var value = metadata.GetBlobReader(attribute.Value);
            value.ReadUInt16();
            return ((SwapLevel)value.ReadInt32(), value.ReadSerializedString());
        }

        return (null, null);
    }

    private static bool UsesComponentAttribute(MetadataReader metadata)
    {
        foreach (var handle in metadata.TypeReferences)
        {
            if (Is(metadata, handle, typeof(ComponentAttribute)) || Is(metadata, handle, typeof(MaterialPartAttribute)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Is(MetadataReader metadata, TypeReferenceHandle handle, Type type)
    {
        var reference = metadata.GetTypeReference(handle);
        return metadata.StringComparer.Equals(reference.Name, type.Name)
               && metadata.StringComparer.Equals(reference.Namespace, type.Namespace!);
    }
}
