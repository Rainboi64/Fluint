using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public class GeometryVertex : IVertex
{
    public Vector3 Position { get; set; }
    public bool Selected { get; set; }
    public IHalfEdge HalfEdge { get; internal set; }
}
