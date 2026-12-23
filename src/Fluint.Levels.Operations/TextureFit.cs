//
// TextureFit.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

internal static class TextureFit
{
    /// <summary>
    ///     Keeps textures looking the same when a solid goes from one place to another without having been moved, as when it goes
    ///     into a prefab or comes out of a copy. Otherwise a pattern that is fixed to the world would jump.
    /// </summary>
    /// <param name="solid">The shape.</param>
    /// <param name="from">Where it was, as far as its textures are concerned.</param>
    /// <param name="to">Where it is now.</param>
    public static Solid KeepTextures(this Solid solid, Pose from, Pose to)
    {
        return from == to ? solid : solid.WithFaces(face =>
        {
            if (face.Mapping.Space == TextureSpace.Object)
            {
                return face;
            }

            // The pattern cannot stay fixed to the world and turn. Fixed to the object, it can.
            var mapping = from.Rotation == to.Rotation ? face.Mapping : face.Mapping with { Space = TextureSpace.Object };
            Double3 corner = solid.Position(face.Vertices[0]);
            var normal = solid.Normal(face);
            var (u, v) = face.Mapping.Project(corner, normal, from);
            var (newU, newV) = mapping.Project(corner, normal, to);
            return face with
            {
                Mapping = mapping with
                {
                    Offset = new Vector2((float)(mapping.Offset.X + u - newU), (float)(mapping.Offset.Y + v - newV))
                }
            };
        });
    }
}
