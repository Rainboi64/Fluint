using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Objects;

namespace Fluint.Graphics.RayTracer.Scenes;

public readonly record struct SceneTriangle(Vector3 A, Vector3 B, Vector3 C);

public sealed record SceneMesh(Color4 Color, ImmutableArray<SceneTriangle> Triangles);

/// <summary>
///     A copy of the scene, frozen at the moment it was captured. It holds values only (positions, colours),
///     no references into the editor's meshes, so the ray tracer's threads can read it for as long as they
///     like while the editor keeps changing the real meshes on the main thread.
/// </summary>
public sealed class SceneSnapshot
{
    private SceneSnapshot(ImmutableArray<SceneMesh> meshes, ImmutableArray<BlackHoleParams> blackHoles)
    {
        Meshes = meshes;
        BlackHoles = blackHoles;
    }

    public ImmutableArray<SceneMesh> Meshes { get; }
    public ImmutableArray<BlackHoleParams> BlackHoles { get; }

    /// <summary>
    ///     Copies the meshes. Call it on the thread that owns them (the main thread): this is the only moment
    ///     the live meshes are read.
    /// </summary>
    public static SceneSnapshot Capture(IEnumerable<IGeometryMesh> meshes, IEnumerable<BlackHoleParams> blackHoles)
    {
        var capturedMeshes = ImmutableArray.CreateBuilder<SceneMesh>();

        foreach (var mesh in meshes)
        {
            var color = new Color4(mesh.BaseColor.X, mesh.BaseColor.Y, mesh.BaseColor.Z, 1f);
            if (color.Red == 0f && color.Green == 0f && color.Blue == 0f)
                color = new Color4(0.8f, 0.8f, 0.8f, 1f);

            var triangles = ImmutableArray.CreateBuilder<SceneTriangle>();

            foreach (var face in mesh.Faces)
            {
                // Fan triangulation: (v0, v1, v2), (v0, v2, v3), ...
                Vector3 first = default, previous = default;
                int index = 0;

                foreach (var vertex in mesh.GetFaceVertices(face))
                {
                    var position = vertex.Position;

                    if (index == 0)
                        first = position;
                    else if (index >= 2)
                        triangles.Add(new SceneTriangle(first, previous, position));

                    previous = position;
                    index++;
                }
            }

            capturedMeshes.Add(new SceneMesh(color, triangles.ToImmutable()));
        }

        return new SceneSnapshot(capturedMeshes.ToImmutable(), [..blackHoles]);
    }
}
