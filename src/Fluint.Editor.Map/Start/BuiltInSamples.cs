//
// BuiltInSamples.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;

namespace Fluint.Editor.Map.Start;

/// <summary>The samples that come with the program. <c>samples/start.json</c> beside it says which files belong to each. In a page they are fetched instead, and there is no such file.</summary>
public sealed class BuiltInSamples : ISampleSource
{
    private readonly string _folder;
    private IReadOnlyList<Sample>? _samples;

    public BuiltInSamples() : this(Path.Combine(AppContext.BaseDirectory, "samples"))
    {
    }

    internal BuiltInSamples(string folder)
    {
        _folder = folder;
    }

    public IReadOnlyList<Sample> Samples => _samples ??= Read();

    private List<Sample> Read()
    {
        var list = Path.Combine(_folder, "start.json");
        return !File.Exists(list) ? [] : [.. JsonSerializer.Deserialize<Entry[]>(File.ReadAllBytes(list), JsonSerializerOptions.Web)!.Select((entry, place) =>
            new Sample(entry.Id, entry.Title, () => FilesOf(entry)) { Place = place, Picture = () => File.ReadAllBytes(Path.Combine(_folder, entry.Picture)) })];
    }

    private List<ProjectFile> FilesOf(Entry entry)
    {
        var files = new List<ProjectFile>();
        foreach (var (to, from) in entry.Files)
        {
            var path = Path.Combine(_folder, from);
            if (Directory.Exists(path))
            {
                files.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Where(file => !Path.GetFileName(file).StartsWith('.'))
                    .Select(file => new ProjectFile($"{to}/{Path.GetRelativePath(path, file).Replace('\\', '/')}".TrimStart('/'), File.ReadAllBytes(file))));
            }
            else
            {
                files.Add(new ProjectFile(to, File.ReadAllBytes(path)));
            }
        }

        return files;
    }

    /// <param name="Files">Where each file or folder goes in the project, and where it is among the samples. An empty name is the project itself.</param>
    private sealed record Entry(string Id, string Title, string Picture, Dictionary<string, string> Files);
}
