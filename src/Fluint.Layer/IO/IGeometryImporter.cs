using Fluint.Layer.Graphics.Geometry;

namespace Fluint.Layer.IO;

[Initialization(InitializationMethod.Instanced)]
public interface IGeometryImporter : IModule
{
    string[] FileExtenstions { get; }
    IGeometryMesh[] ImportGeometry(string fileName);
}
