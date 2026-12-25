//
// SkinBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Triangles that show an image, sorted by material, because the graphics card draws those with the same image in one go.</summary>
/// <remarks>Faces without an image are in one too, all together and with no name of a material.</remarks>
internal sealed class SkinBatch(IGraphicsFactory factory) : IDisposable
{
    private readonly Dictionary<string, Part> _parts = new(StringComparer.Ordinal);

    /// <summary>The materials that there is something of.</summary>
    public IEnumerable<string> Materials => _parts.Where(part => part.Value.Corners.Count > 0).Select(part => part.Key);

    public void Clear()
    {
        foreach (var part in _parts.Values)
        {
            part.Corners.Clear();
        }
    }

    /// <param name="item">The block.</param>
    /// <param name="face">One of its faces.</param>
    /// <param name="image">Its image, or null.</param>
    /// <param name="color">Its colour without an image, as one number.</param>
    /// <param name="number">A number of the block that no other one has.</param>
    /// <param name="surface">The number of its material in <see cref="ShapeStore.Materials" />, for how it reflects light. 0 for a mark that is not really there.</param>
    public void Add(SceneObject item, SceneFace face, MaterialImage? image, uint color = 0, int number = 0, int surface = 0)
    {
        var material = image == null ? "" : face.Material;
        if (!_parts.TryGetValue(material, out var part))
        {
            _parts.Add(material, part = new Part());
        }

        var facts = new Vector3(color, number, surface);
        if (image == null)
        {
            foreach (var corner in face.Triangles)
            {
                part.Corners.Add(new Vertex(item.Points[face.Corners[corner]], Vector2.Zero, face.Normals?[corner] ?? face.Normal, facts));
            }

            return;
        }

        var places = new (double U, double V)[face.Corners.Length];
        var (left, bottom) = (double.MaxValue, double.MaxValue);
        for (var i = 0; i < places.Length; i++)
        {
            places[i] = image.CoordinateAt(face.Skin.At(i));
            (left, bottom) = (Math.Min(left, places[i].U), Math.Min(bottom, places[i].V));
        }

        // A graphics card calculates with few digits. Whole repeats make no difference, and far from the origin there are many.
        // But a script knows where it is, and does not have to repeat.
        (left, bottom) = ReferenceEquals(image, MaterialTextures.Calculated) ? (0, 0) : (Math.Floor(left), Math.Floor(bottom));
        foreach (var corner in face.Triangles)
        {
            // Images have their first row at the top, and there v grows upwards.
            part.Corners.Add(new Vertex(item.Points[face.Corners[corner]], new Vector2((float)(places[corner].U - left), (float)(bottom - places[corner].V)), face.Normals?[corner] ?? face.Normal, facts));
        }
    }

    public void Upload()
    {
        foreach (var (material, part) in _parts.ToList())
        {
            if (part.Corners.Count == 0)
            {
                part.Buffer?.Dispose();
                _parts.Remove(material);
                continue;
            }

            part.Buffer ??= factory.CreateVertexBuffer(Array.Empty<Vertex>());
            part.Buffer.Initialize<Vertex>(CollectionsMarshal.AsSpan(part.Corners));
        }
    }

    public bool Has(string material)
    {
        return _parts.TryGetValue(material, out var part) && part.Corners.Count > 0;
    }

    public void Draw(ICommandList list, string material)
    {
        if (_parts.TryGetValue(material, out var part) && part.Corners.Count > 0)
        {
            list.SetVertexBuffer(part.Buffer);
            list.Draw(part.Corners.Count);
        }
    }

    /// <summary>Everything in it, whatever the image.</summary>
    public void DrawAll(ICommandList list)
    {
        foreach (var material in _parts.Keys)
        {
            Draw(list, material);
        }
    }

    public void Dispose()
    {
        foreach (var part in _parts.Values)
        {
            part.Buffer?.Dispose();
        }

        _parts.Clear();
    }

    private sealed class Part
    {
        public IVertexBuffer? Buffer;

        public List<Vertex> Corners
        {
            get;
        } = [];
    }

    /// <summary><see cref="VertexType.PositionTextureNormalTangent" />. In place of the tangent are the colour, the number of the block and that of the material.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct Vertex(Vector3 position, Vector2 texture, Vector3 normal, Vector3 facts)
    {
        public readonly Vector3 Position = position;
        public readonly Vector2 Texture = texture;
        public readonly Vector3 Normal = normal;
        public readonly Vector3 Facts = facts;
    }
}
