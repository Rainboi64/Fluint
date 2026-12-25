//
// World.Grounds.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>Surfaces over a grid, which scripts can change in every step.</summary>
/// <remarks>
///     A ground of a million cells would be two million triangles, and rain changes them all. So there are only small patches of it where something is, and a patch is made again only when
///     a corner of it is at another height than before.
/// </remarks>
internal sealed partial class World
{
    // So many squares a patch is wide and deep.
    private const int PatchSide = 16;

    // How much the ground under something that sleeps has to change to wake it up, in metres.
    private const float Noticed = 0.005f;

    private readonly List<Ground> _grounds = [];
    private readonly Func<Entity, HeightField?> _surfaceOf;

    private sealed class Ground(StableId id, Entity entity, MaterialMatter matter)
    {
        public readonly Dictionary<(int East, int South), Patch> Patches = [];
        public StableId Id => id;
        public Entity Entity => entity;
        public MaterialMatter Matter => matter;
        public HeightField? Field;
        public long Version = -1;
    }

    private sealed class Patch
    {
        public readonly float[] Heights = new float[(PatchSide + 1) * (PatchSide + 1)];
        public StaticHandle Handle;
        public TypedIndex Shape;
        public bool IsThere;

        /// <summary>The cells as they were when it was last compared.</summary>
        public long Version = -1;
    }

    private void FollowGrounds(bool isFirst)
    {
        for (var index = 0; index < _grounds.Count; index++)
        {
            var ground = _grounds[index];
            var field = _surfaceOf(ground.Entity);
            if (field != ground.Field)
            {
                foreach (var patch in ground.Patches.Values)
                {
                    Remove(patch);
                }

                ground.Patches.Clear();
                (ground.Field, ground.Version) = (field, -1);
            }

            if (field == null)
            {
                continue;
            }

            var isNew = ground.Version != field.Field.Version;
            ground.Version = field.Field.Version;
            foreach (var body in _bodies)
            {
                Follow(ground, index, field, body, isNew, isFirst);
            }

            foreach (var driven in _driven)
            {
                if (driven.Part is { IsFree: true, IsAsleep: true })
                {
                    Watch(index, field, driven, isNew);
                }
                else if (driven.Part.IsFree)
                {
                    Bring(ground, field, _simulation.Bodies[driven.Handle]);
                }
            }
        }
    }

    // When the ground under a machine that sleeps comes up or goes down, it wakes. Slow changes add up.
    private void Watch(int index, HeightField field, Driven driven, bool isNew)
    {
        if (driven.Under.Length != _grounds.Count)
        {
            driven.Under = new float?[_grounds.Count];
            isNew = true;
        }

        if (!isNew)
        {
            return;
        }

        var position = _simulation.Bodies[driven.Handle].Pose.Position;
        var height = field.Under(new Layer.Mathematics.Vector3(position.X, position.Y, position.Z))?.Position.Y;
        if (driven.Under[index] is { } before && (height == null || Math.Abs(height.Value - before) > Noticed))
        {
            WakeMachine(driven.Part.Machine);
        }

        driven.Under[index] ??= height;
    }

    private void Follow(Ground ground, int index, HeightField field, Body body, bool isNew, bool isFirst)
    {
        if (body.Under.Length != _grounds.Count)
        {
            Array.Resize(ref body.Under, _grounds.Count);
        }

        var reference = _simulation.Bodies[body.Handle];
        var isAwake = reference.Awake;
        if (!isAwake && !isNew && !isFirst)
        {
            return;
        }

        var position = reference.Pose.Position;
        var under = field.Under(new Layer.Mathematics.Vector3(position.X, position.Y, position.Z));
        ref var before = ref body.Under[index];
        if (under is { } place)
        {
            if (!isAwake && Math.Abs(place.Position.Y - before.Height) > Noticed)
            {
                _simulation.Awakener.AwakenBody(body.Handle);
                reference = _simulation.Bodies[body.Handle];
                isAwake = true;
            }

            // Perhaps the ground has come up while it still stood fast. Then it is in it now, or even under it.
            if (!before.IsKnown)
            {
                reference.UpdateBounds();
                before.IsAbove = body.Things.Exists(one => one.Thing.StoodAbove) || reference.BoundingBox.Max.Y > place.Position.Y;
            }

            // The ground has come up through it, or it was too fast. From below a surface is open, so it would fall for ever.
            if (before.IsAbove && position.Y < place.Position.Y)
            {
                if (!isAwake)
                {
                    _simulation.Awakener.AwakenBody(body.Handle);
                    reference = _simulation.Bodies[body.Handle];
                    isAwake = true;
                }

                position.Y = place.Position.Y;
                reference.Pose.Position = position;
                reference.Velocity.Linear.Y = Math.Max(0, reference.Velocity.Linear.Y);
            }

            // What sleeps is compared with how it was when it fell asleep, so that slow changes add up.
            before = (true, position.Y >= place.Position.Y, isAwake ? place.Position.Y : before.Height);
        }
        else
        {
            before = (true, false, 0);
        }

        if (!isAwake && !isFirst)
        {
            return;
        }

        Bring(ground, field, reference);
    }

    // The patches around where something is and goes.
    private void Bring(Ground ground, HeightField field, BodyReference reference)
    {
        reference.UpdateBounds();
        var box = reference.BoundingBox;
        var ahead = reference.Velocity.Linear * (float)Layer.Machines.LevelMotion.TimeStep;
        var (min, max) = (Vector3.Min(box.Min, box.Min + ahead), Vector3.Max(box.Max, box.Max + ahead));
        var info = field.Field.Info;
        var (west, east) = (PatchOf(min.X, info.At.X), PatchOf(max.X, info.At.X));
        var (north, south) = (PatchOf(min.Z, info.At.Z), PatchOf(max.Z, info.At.Z));
        for (var z = Math.Max(0, north); z <= Math.Min((field.South - 1) / PatchSide, south); z++)
        {
            for (var x = Math.Max(0, west); x <= Math.Min((field.East - 1) / PatchSide, east); x++)
            {
                Bring(ground, field, x, z);
            }
        }

        // The corners are over the middles of the cells, and one more on each side.
        int PatchOf(float at, float start)
        {
            return (int)Math.Clamp(MathF.Floor(((at - start) / info.CellSize + 0.5f) / PatchSide), -1, int.MaxValue / 2);
        }
    }

    private void Bring(Ground ground, HeightField field, int patchEast, int patchSouth)
    {
        if (!ground.Patches.TryGetValue((patchEast, patchSouth), out var patch))
        {
            ground.Patches.Add((patchEast, patchSouth), patch = new Patch());
        }

        if (patch.Version == field.Field.Version)
        {
            return;
        }

        patch.Version = field.Field.Version;
        var (firstEast, firstSouth) = (patchEast * PatchSide, patchSouth * PatchSide);
        var (width, depth) = (Math.Min(PatchSide, field.East - firstEast), Math.Min(PatchSide, field.South - firstSouth));
        var isSame = patch.IsThere;
        for (var z = 0; z <= depth; z++)
        {
            for (var x = 0; x <= width; x++)
            {
                ref var known = ref patch.Heights[x + z * (PatchSide + 1)];
                var height = field.HeightOf(firstEast + x, firstSouth + z);
                isSame &= height == known;
                known = height;
            }
        }

        if (isSame)
        {
            return;
        }

        Remove(patch);
        _pool.Take<Triangle>(width * depth * 2, out var triangles);
        var count = 0;
        for (var z = 0; z < depth; z++)
        {
            for (var x = 0; x < width; x++)
            {
                var (a, b, c, d) = (Corner(x, z), Corner(x + 1, z), Corner(x, z + 1), Corner(x + 1, z + 1));

                // The library looks at a triangle from the other side than Fluint.
                triangles[count++] = new Triangle(a, b, d);
                triangles[count++] = new Triangle(a, d, c);
            }
        }

        patch.Shape = _simulation.Shapes.Add(new Mesh(triangles, Vector3.One, _pool));
        patch.Handle = _simulation.Statics.Add(new StaticDescription(RigidPose.Identity, patch.Shape));
        patch.IsThere = true;
        Put(_book.Fixed, patch.Handle.Value, ground.Matter, _book.NumberOf(new MotionId(ground.Id)));

        Vector3 Corner(int x, int z)
        {
            return new Vector3(field.XOf(firstEast + x), patch.Heights[x + z * (PatchSide + 1)], field.ZOf(firstSouth + z));
        }
    }

    private void Remove(Patch patch)
    {
        if (patch.IsThere)
        {
            _simulation.Statics.Remove(patch.Handle);
            _simulation.Shapes.RemoveAndDispose(patch.Shape, _pool);
            patch.IsThere = false;
        }
    }
}
