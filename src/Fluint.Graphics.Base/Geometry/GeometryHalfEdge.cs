using Fluint.Layer.Graphics.Geometry;

namespace Fluint.Graphics.Base.Geometry;

public class GeometryHalfEdge : IHalfEdge
{
    public IVertex Origin { get; internal set; }
    public IHalfEdge Twin { get; internal set; }
    public IHalfEdge Next { get; internal set; }
    public IHalfEdge Prev { get; internal set; }
    public IFace Face { get; internal set; }
    internal GeometryEdge Edge { get; set; }
}
