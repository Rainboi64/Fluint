//
// LineBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Lines and coloured triangles collected on the processor and then copied to the graphics card in one go.</summary>
internal sealed class LineBatch : IDisposable
{
    private readonly IGraphicsFactory _factory;
    private PositionColorVertex[] _corners = new PositionColorVertex[256];
    private Vector4[] _ends = new Vector4[256];
    private IStructuredBuffer? _lineBuffer;
    private int _lineEntries;
    private IVertexBuffer? _triangleBuffer;

    public LineBatch(IGraphicsFactory factory)
    {
        _factory = factory;
    }

    public int LineCorners => _lineEntries * 3; // Two entries are one line, and one line is six corners. An outline takes the room of two.

    public int TriangleCorners
    {
        get;
        private set;
    }

    public void Clear()
    {
        _lineEntries = 0;
        TriangleCorners = 0;
    }

    public void Line(Vector3 from, Vector3 to, float color, float width = 1)
    {
        if (_lineEntries + 2 > _ends.Length)
        {
            Array.Resize(ref _ends, _ends.Length * 2);
        }

        _ends[_lineEntries++] = new Vector4(from, color);
        _ends[_lineEntries++] = new Vector4(to, width);
    }

    /// <summary>A line between two faces of something round. It is only drawn in views that see one of the faces and not the other, or, when it is plain, left out like that by drawings.</summary>
    public void Outline(Vector3 from, Vector3 to, SoftEdge sides, float color, float width = 1)
    {
        Line(from, to, color, -width);
        Line(sides.Left, sides.Right, sides.IsPlain ? 1 : 0, 0); // Not a line, but what the one before it needs.
    }

    public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector4 color)
    {
        if (TriangleCorners + 3 > _corners.Length)
        {
            Array.Resize(ref _corners, _corners.Length * 2);
        }

        _corners[TriangleCorners++] = new PositionColorVertex(a, color);
        _corners[TriangleCorners++] = new PositionColorVertex(b, color);
        _corners[TriangleCorners++] = new PositionColorVertex(c, color);
    }

    public void Upload()
    {
        if (_lineEntries > 0)
        {
            _lineBuffer ??= _factory.CreateStructuredBuffer();
            _lineBuffer.UpdateData(_ends, _lineEntries);
        }

        if (TriangleCorners > 0)
        {
            _triangleBuffer ??= _factory.CreateVertexBuffer(Array.Empty<PositionColorVertex>());
            _triangleBuffer.Initialize<PositionColorVertex>(_corners.AsSpan(0, TriangleCorners));
        }
    }

    public void DrawLines(ICommandList list)
    {
        if (_lineEntries > 0)
        {
            list.SetStructuredBuffer(_lineBuffer, 0);
            list.Draw(LineCorners);
        }
    }

    public void DrawTriangles(ICommandList list)
    {
        if (TriangleCorners > 0)
        {
            list.SetVertexBuffer(_triangleBuffer);
            list.Draw(TriangleCorners);
        }
    }

    public void Dispose()
    {
        _lineBuffer?.Dispose();
        _triangleBuffer?.Dispose();
    }
}
