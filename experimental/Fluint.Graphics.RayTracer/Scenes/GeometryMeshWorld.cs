using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Graphics.RayTracer.Objects;

namespace Fluint.Graphics.RayTracer.Scenes;

/// <summary>
///     What the ray tracer should draw: the editor's meshes plus the black holes added on top. It lives on the
///     main thread and is never handed to the ray tracer itself; the ray tracer only ever gets the
///     <see cref="SceneSnapshot" /> that <see cref="TryCapture" /> copies out of it.
/// </summary>
public class GeometryMeshWorld
{
    private readonly IGeometrySystem _geometry;
    private readonly Dictionary<IGeometryMesh, int> _versions = new();
    private bool _dirty = true;

    public List<BlackHoleParams> BlackHoles { get; } = new();

    public GeometryMeshWorld(IGeometrySystem geometry)
    {
        _geometry = geometry;
    }

    /// <summary>
    ///     Call after changing <see cref="BlackHoles" />. The next <see cref="TryCapture" /> then produces a
    ///     new snapshot.
    /// </summary>
    public void Rebuild() => _dirty = true;

    /// <summary>
    ///     Copies the scene if it changed since the last capture. Main thread only.
    /// </summary>
    public bool TryCapture(out SceneSnapshot? snapshot)
    {
        var meshes = _geometry.Meshes;

        bool changed = _dirty
            || meshes.Count != _versions.Count
            || meshes.Any(m => !_versions.TryGetValue(m, out int v) || v != m.Version);

        if (!changed)
        {
            snapshot = null;
            return false;
        }

        _versions.Clear();
        foreach (var mesh in meshes)
            _versions[mesh] = mesh.Version;

        _dirty = false;
        snapshot = SceneSnapshot.Capture(meshes, BlackHoles);
        return true;
    }
}
