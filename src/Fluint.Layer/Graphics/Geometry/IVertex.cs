using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.Geometry;

public interface IVertex
{
    Vector3 Position { get; set; }
    bool Selected { get; set; }
    IHalfEdge HalfEdge { get; }
}
