namespace Fluint.Layer.Graphics.Geometry;

public interface IFace
{
    IHalfEdge HalfEdge { get; }
    bool Selected { get; set; }
}
