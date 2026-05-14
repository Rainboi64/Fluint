namespace Fluint.Layer.Graphics.Geometry;

public interface IEdge
{
    IHalfEdge HalfEdge { get; }
    bool Selected { get; set; }
}
