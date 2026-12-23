using System.Collections.Generic;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Commands;

public sealed class TransformCommand : IUndoableEdit
{
    private readonly Dictionary<IVertex, Vector3> _before;
    private readonly Dictionary<IVertex, Vector3> _after;
    private readonly IGeometrySystem               _system;

    public TransformCommand(
        Dictionary<IVertex, Vector3> before,
        Dictionary<IVertex, Vector3> after,
        IGeometrySystem system)
    {
        _before = before;
        _after  = after;
        _system = system;
    }

    public void Execute()
    {
        foreach (var (v, pos) in _after) v.Position = pos;
        _system.InvalidateGeometry();
    }

    public void Undo()
    {
        foreach (var (v, pos) in _before) v.Position = pos;
        _system.InvalidateGeometry();
    }
}
