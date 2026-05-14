namespace Fluint.Layer.Graphics.Geometry;

public interface IHalfEdge
{
    IVertex Origin { get; }
    IHalfEdge Twin { get; }
    IHalfEdge Next { get; }
    IHalfEdge Prev { get; }
    IFace Face { get; }
}
