using Fluint.Layer.Graphics.Geometry;

namespace Fluint.Graphics.Base.Geometry;

public class GeometryEdge : IEdge
{
    public IHalfEdge HalfEdge { get; internal set; }
    public bool Selected { get; set; }
}
