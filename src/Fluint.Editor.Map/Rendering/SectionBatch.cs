//
// SectionBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What stands out in the cut faces of a view, as in the rest of the level.</summary>
/// <param name="Version">Another one whenever something else stands out.</param>
/// <param name="Mine">What the person has selected.</param>
/// <param name="Hovered">What a click would take.</param>
/// <param name="Inside">What the person works in: the block that is edited, or the group.</param>
internal sealed record SectionMarks(int Version, HashSet<StableId> Mine, HashSet<StableId> Hovered, HashSet<StableId> Inside)
{
    public static readonly SectionMarks None = new(0, [], [], []);
}

/// <summary>The cut faces of one view. Only what has changed is cut again.</summary>
internal sealed class SectionBatch(IGraphicsFactory factory) : IDisposable
{
    private const int Patterns = 8;

    private readonly Dictionary<SceneObject, (int Version, CutFace[] Faces)> _cut = [];
    private readonly Dictionary<string, int> _patterns = new(StringComparer.Ordinal);
    private readonly Sheet _all = new(factory), _inside = new(factory);
    private readonly LineBatch _marks = new(factory);
    private ViewSection _section;
    private MapScene? _scene;
    private (int Version, int Motions) _sceneOf = (-1, -1);
    private (int Palette, int Materials, SectionStyle Style) _colors = (-1, -1, default);
    private int _marksOf = -1;

    /// <summary>Another number whenever there are other cut faces.</summary>
    public int Version
    {
        get;
        private set;
    }

    /// <summary>How many objects were cut so far. For measuring and tests.</summary>
    public int Cuts
    {
        get;
        private set;
    }

    /// <summary>How many triangles there are. For tests.</summary>
    public int Triangles => _all.Triangles;

    public void Update(MapScene scene, LevelGeometry geometry, Palette palette, ViewSection section, SectionStyle style, SectionMarks marks)
    {
        var isChanged = false;
        if (!ReferenceEquals(scene, _scene) || section != _section)
        {
            _cut.Clear();
            (_scene, _section, _sceneOf) = (scene, section, (-1, -1));
        }

        if (_sceneOf != (scene.Version, scene.Motions))
        {
            isChanged = _sceneOf.Version == scene.Version ? Follow(scene.Moving.Concat(scene.Surfaces)) : FollowAll(scene);
            _sceneOf = (scene.Version, scene.Motions);
        }

        var isRecoloured = _colors != (palette.Version, scene.MaterialVersion, style);
        if (!isChanged && !isRecoloured && _marksOf == marks.Version)
        {
            return;
        }

        if (isChanged)
        {
            Version++;
        }

        (_colors, _marksOf) = ((palette.Version, scene.MaterialVersion, style), marks.Version);
        _all.Clear();
        _inside.Clear();
        _marks.Clear();
        var ink = Packed(style.Ink);
        foreach (var (item, (_, faces)) in _cut)
        {
            if (faces.Length == 0)
            {
                continue;
            }

            var isInside = marks.Inside.Count > 0 && scene.IsIn(item, marks.Inside);
            var isMine = marks.Mine.Count > 0 && scene.IsIn(item, marks.Mine) && item.Kind is not (LevelObjectKind.Living or LevelObjectKind.Piece);
            var isMarked = isMine || (marks.Hovered.Count > 0 && scene.IsIn(item, marks.Hovered));
            foreach (var face in faces)
            {
                var (color, pattern) = (Packed(new Vector4(geometry.ColorOf(scene, palette, face.Material), 1)), _patterns.GetValueOrDefault(face.Material));
                _all.Add(face, color, pattern, ink, style.Outline);
                if (isInside)
                {
                    _inside.Add(face, color, pattern, ink, style.Outline);
                }

                if (isMarked)
                {
                    Mark(face, isMine ? palette.Accent : palette.Hovered, isMine ? 2.2f : 1.6f, isMine ? 0.2f : 0);
                }
            }
        }

        _all.Upload();
        _inside.Upload();
        _marks.Upload();
    }

    /// <summary>The faces, for a pipeline with <see cref="MapShaders.SectionVertex" />.</summary>
    public void DrawFaces(ICommandList commands, bool onlyInside = false)
    {
        (onlyInside ? _inside : _all).DrawFaces(commands);
    }

    /// <summary>The lines around them.</summary>
    public LineBatch Lines(bool onlyInside = false)
    {
        return (onlyInside ? _inside : _all).Lines;
    }

    /// <summary>Those of what is selected or pointed at once more, in the colour for that.</summary>
    public LineBatch Marks => _marks;

    public void Dispose()
    {
        _all.Dispose();
        _inside.Dispose();
        _marks.Dispose();
    }

    private bool FollowAll(MapScene scene)
    {
        var shown = scene.Shown.Where(item => item is { HasGeometry: true, IsHidden: false }).ToHashSet();
        foreach (var gone in _cut.Keys.Where(item => !shown.Contains(item)).ToList())
        {
            _cut.Remove(gone);
        }

        Follow(shown);
        // The same one for a material wherever the plane is. Two get the same only when there are more materials than patterns.
        _patterns.Clear();
        var taken = new HashSet<int>();
        foreach (var material in shown.Where(item => !item.IsMark).SelectMany(item => item.Materials).Where(material => material.Length > 0).Distinct().Order(StringComparer.Ordinal))
        {
            var pattern = material.Aggregate(17, (sum, letter) => (sum * 31 + letter) & 0xffffff) % (Patterns - 1);
            for (var i = 0; i < Patterns - 1 && taken.Contains(pattern); i++)
            {
                pattern = (pattern + 1) % (Patterns - 1);
            }

            taken.Add(pattern);
            _patterns[material] = pattern + 1;
        }

        return true;
    }

    private bool Follow(IEnumerable<SceneObject> items)
    {
        var isChanged = false;
        foreach (var item in items)
        {
            if (item.IsHidden || (_cut.TryGetValue(item, out var known) && known.Version == item.Version))
            {
                continue;
            }

            var before = _cut.GetValueOrDefault(item).Faces;
            var faces = SectionCutter.Cut(item, _section);
            Cuts += faces.Length > 0 ? 1 : 0;
            isChanged |= faces.Length > 0 || before is { Length: > 0 };
            _cut[item] = (item.Version, faces);
        }

        return isChanged;
    }

    private void Mark(CutFace face, uint color, float width, float tint)
    {
        for (var i = 0; i < face.Lines.Length; i += 2)
        {
            _marks.Line(face.Lines[i], face.Lines[i + 1], color, width);
        }

        for (var i = 0; i < face.Triangles.Length && tint > 0; i += 3)
        {
            _marks.Triangle(face.Triangles[i], face.Triangles[i + 1], face.Triangles[i + 2], new Vector4(Palette.Rgb(color), tint));
        }
    }

    private static uint Packed(Vector4 color)
    {
        return ((uint)(Math.Clamp(color.X, 0, 1) * 255 + 0.5f) << 16) | ((uint)(Math.Clamp(color.Y, 0, 1) * 255 + 0.5f) << 8) | (uint)(Math.Clamp(color.Z, 0, 1) * 255 + 0.5f);
    }

    /// <summary>Faces that are drawn together, with the lines around them.</summary>
    private sealed class Sheet(IGraphicsFactory factory) : IDisposable
    {
        // OpenGL promises no more entries in one buffer than 65536. This is the last number below that with whole triangles.
        private const int Most = 65535;

        private readonly List<IStructuredBuffer> _buffers = [];
        private readonly List<Vector4> _corners = [];

        public LineBatch Lines
        {
            get;
        } = new(factory);

        public int Triangles => _corners.Count / 3;

        public void Clear()
        {
            _corners.Clear();
            Lines.Clear();
        }

        public void Add(CutFace face, uint color, int pattern, uint ink, float width)
        {
            for (var i = 0; i < face.Triangles.Length; i++)
            {
                _corners.Add(new Vector4(face.Triangles[i], (i % 3) switch { 0 => color, 1 => pattern, _ => 0 }));
            }

            for (var i = 0; i < face.Lines.Length && width > 0; i += 2)
            {
                Lines.Line(face.Lines[i], face.Lines[i + 1], ink, width);
            }
        }

        public void Upload()
        {
            for (var first = 0; first < _corners.Count; first += Most)
            {
                if (_buffers.Count == first / Most)
                {
                    _buffers.Add(factory.CreateStructuredBuffer());
                }

                var part = _corners.GetRange(first, Math.Min(Most, _corners.Count - first)).ToArray();
                _buffers[first / Most].UpdateData(part, part.Length);
            }

            Lines.Upload();
        }

        public void DrawFaces(ICommandList commands)
        {
            for (var first = 0; first < _corners.Count; first += Most)
            {
                commands.SetStructuredBuffer(_buffers[first / Most], 0);
                commands.Draw(Math.Min(Most, _corners.Count - first));
            }
        }

        public void Dispose()
        {
            foreach (var buffer in _buffers)
            {
                buffer.Dispose();
            }

            Lines.Dispose();
        }
    }
}
