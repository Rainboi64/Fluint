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
using Fluint.Layer.Levels.Map;

namespace Fluint.Editor.Map.Start;

/// <summary>
///     The samples that come with the program: every folder in <c>samples/start</c> beside it is a project, with its title and place in <c>sample.json</c>, or without a place when it has no card, and its
///     picture in <c>sample.jpg</c>. In a page they are fetched instead, and there is no such folder.
/// </summary>
public sealed class BuiltInSamples : ISampleSource
{
    private const string About = "sample.json", Picture = "sample.jpg";

    private readonly string _folder;
    private IReadOnlyList<Sample>? _samples;

    public BuiltInSamples() : this(Path.Combine(AppContext.BaseDirectory, "samples", "start"))
    {
    }

    internal BuiltInSamples(string folder)
    {
        _folder = folder;
    }

    public IReadOnlyList<Sample> Samples => _samples ??= Read();

    private List<Sample> Read()
    {
        return !Directory.Exists(_folder) ? [] : [.. Directory.EnumerateDirectories(_folder).Where(folder => File.Exists(Path.Combine(folder, About))).Select(Of).OrderBy(sample => sample.Place)
            .ThenBy(sample => sample.Id, StringComparer.Ordinal)];
    }

    private static Sample Of(string folder)
    {
        var entry = JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(Path.Combine(folder, About)), JsonSerializerOptions.Web)!;
        var picture = Path.Combine(folder, Picture);
        return new Sample(Path.GetFileName(folder), entry.Title, () => FilesIn(folder)) { Place = entry.Place, Picture = () => File.Exists(picture) ? File.ReadAllBytes(picture) : null };
    }

    private static List<ProjectFile> FilesIn(string folder)
    {
        return [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => (File: file, Path: Path.GetRelativePath(folder, file).Replace('\\', '/')))
            .Where(file => file.Path is not (About or Picture) && !Path.GetFileName(file.Path).StartsWith('.')).Select(file => new ProjectFile(file.Path, File.ReadAllBytes(file.File)))];
    }

    private sealed record Entry(string Title, int? Place = null);
}
