//
// CopyFile.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Storage;

namespace Fluint.Levels.Keeping;

/// <summary>A copy on the disk: one line about the level, and then its file as it would be when it was saved.</summary>
/// <param name="File">Where it is.</param>
/// <param name="Folder">The project.</param>
/// <param name="Path">The file of the level, or null.</param>
/// <param name="Fingerprint">Of that file when it was read or written last.</param>
/// <param name="IsPrefab">Whether it is a prefab.</param>
internal sealed record CopyFile(KeptFile File, string Folder, string? Path, string? Fingerprint, bool IsPrefab)
{
    private const int Version = 1;

    // The first line is a few hundred characters.
    private const int LongestLine = 100_000;

    /// <summary>What <see cref="KeptState" /> says and the draft has not.</summary>
    public static byte[] FirstLine(KeptState state, bool isPrefab, long length)
    {
        // Not with a type of its own: what writes types as JSON remembers them for good, and this module may be replaced.
        var line = new JsonObject
        {
            ["fluint_kept"] = Version, ["folder"] = state.Folder, ["path"] = state.Path, ["fingerprint"] = state.Fingerprint, ["prefab"] = isPrefab, ["length"] = length
        };
        return Encoding.UTF8.GetBytes(line.ToJsonString() + "\n");
    }

    /// <summary>Reads only the first line.</summary>
    /// <exception cref="InvalidDataException">It is something else, or not whole.</exception>
    public static CopyFile Look(IKeptFiles files, KeptFile file)
    {
        using var stream = files.Open(file);
        return Look(stream, file);
    }

    /// <summary>All of it.</summary>
    /// <exception cref="InvalidDataException">It is something else, or not whole.</exception>
    /// <exception cref="LevelEditException">What is in it is no level.</exception>
    public LevelDocument Read(IKeptFiles files, ILevelDocuments documents)
    {
        using var stream = files.Open(File);
        Look(stream, File);
        var content = new byte[stream.Length - stream.Position];
        stream.ReadExactly(content);
        var level = documents.FromBytes(content);
        level.ComeBackAs(Path, Fingerprint, IsPrefab, true);
        return level;
    }

    private static CopyFile Look(Stream stream, KeptFile file)
    {
        try
        {
            var line = new MemoryStream();
            for (var next = stream.ReadByte(); next != '\n'; next = stream.ReadByte())
            {
                if (next < 0 || line.Length > LongestLine)
                {
                    throw new InvalidDataException("It has no first line.");
                }

                line.WriteByte((byte)next);
            }

            var about = JsonNode.Parse(line.ToArray())!;
            if ((int)about["fluint_kept"]! != Version || (long)about["length"]! != stream.Length - stream.Position)
            {
                throw new InvalidDataException("It is not whole, or from another version.");
            }

            return new CopyFile(file, (string)about["folder"]!, (string?)about["path"], (string?)about["fingerprint"], (bool)about["prefab"]!);
        }
        catch (Exception exception) when (exception is JsonException or NullReferenceException or ArgumentNullException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Its first line is something else.", exception);
        }
    }
}
