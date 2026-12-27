//
// LevelDraft.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Editor;

/// <summary>The lines of the file, one for each object, see <see cref="LevelText" />.</summary>
internal sealed class LevelDraft(bool isPrefab) : ILevelDraft
{
    private readonly byte[] _first = LevelText.Begin(isPrefab);
    private readonly SortedDictionary<StableId, byte[]> _lines = [];
    private readonly StringBuilder _text = new();
    private long _length;

    public long Length => _first.Length + _length;

    public IEnumerable<object?> Taking(LevelNews news)
    {
        foreach (var (id, components) in news.Objects)
        {
            if (_lines.Remove(id, out var before))
            {
                _length -= before.Length;
            }

            if (components != null)
            {
                var line = LevelText.Line(id, LevelDocuments.TextOf(components), _text);
                _lines.Add(id, line);
                _length += line.Length;
            }

            yield return null;
        }
    }

    public void WriteTo(Stream stream)
    {
        stream.Write(_first);
        foreach (var line in _lines.Values)
        {
            stream.Write(line);
        }
    }
}
