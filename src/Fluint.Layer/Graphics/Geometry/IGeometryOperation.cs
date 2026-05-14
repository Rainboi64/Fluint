namespace Fluint.Layer.Graphics.Geometry;

public interface IGeometryOperation
{
    string Name { get; }
    bool CanApply(IGeometryMesh mesh);
    void Apply(IGeometryMesh mesh);
}
