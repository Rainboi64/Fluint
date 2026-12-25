//
// Surfaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Growing;

/// <summary>
///     The outside of blocks, copies, groups and living objects, as triangles. Whatever has the same content shares them, so a
///     thousand things on one large one cost its triangles once.
/// </summary>
public sealed class Surfaces(ISolidTriangulator triangulator) : ISurfaces
{
    // A quarter of a millimetre, and a turn that moves something 100 m away by a tenth of one.
    internal const double PlaceStep = 1.0 / 4096;
    private const double TurnStep = 1.0 / 1048576;

    private readonly ShapeCache _shapes = new(triangulator);
    private readonly ConditionalWeakTable<LevelField, Copied> _fields = [];

    public PlacedSurface Of(LevelDocument document, IReadOnlyList<StableId> things, Pose frame, GrownOnGone gone = default, GrowthLinks? links = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(things);
        links ??= new GrowthLinks(document);
        var parts = new List<Part>();
        var grounds = new List<Ground>();
        var remembered = new List<Remembered>();
        var hash = new Fingerprint();
        for (var i = 0; i < things.Count; i++)
        {
            hash.Add((ulong)i + 1);
            foreach (var entity in links.Open(things[i]))
            {
                Add(entity, i);
                if (document.Registry.Has<Grown>(entity))
                {
                    // What was changed by hand is an object of its own.
                    foreach (var member in links.MembersOf(document.IdOf(entity)).Where(member => document.Registry.Has<ByHand>(member)))
                    {
                        Add(member, i);
                    }
                }
            }

            if (!document.Registry.TryGetEntity(things[i], out _) && gone.Things.FirstOrDefault(one => one.Id == things[i]) is { } left)
            {
                remembered.Add(new Remembered(left, i));
                hash.Add((ulong)left.Places.Length);
                foreach (var (point, along, answer) in left.Places)
                {
                    hash.Add(point);
                    hash.Add(along);
                    hash.Add(answer?.Position ?? Vector3.Zero);
                    hash.Add(answer?.Direction ?? Vector3.Zero);
                }
            }
        }

        return new PlacedSurface(new Surface([.. parts], [.. grounds], [.. remembered]), hash.ToString());

        void Add(Entity entity, int thing)
        {
            // As it is at rest: what scripts make of it while they play is gone again after Stop, and nothing should have grown on that.
            if (document.Registry.TryGet<HeightSurface>(entity, out var made))
            {
                if (document.Values.AtRest(made.Value) is { Info.Up: 1 } field)
                {
                    var (height, print) = CopyOf(field);
                    var from = Round(frame);
                    grounds.Add(new Ground(height, from, thing));
                    hash.Add(print);
                    hash.Add(from);
                }

                return;
            }

            var content = document.ContentOf(entity);
            var shape = content != null ? _shapes.Of(content) : document.TryGetSolid(entity, out var solid) ? _shapes.OfSingle(solid) : null;
            if (shape == null)
            {
                return;
            }

            // Rounded, because the same two things a little further on would otherwise be told apart by the last digit of a number.
            // And used rounded, because the form must follow from what the fingerprint says and from nothing else.
            var place = Round(frame.ToLocal(document.PoseOf(entity)));
            parts.Add(new Part(shape, place, thing));
            hash.Add((ulong)parts.Count);
            foreach (var letter in shape.Fingerprint)
            {
                hash.Add(letter);
            }

            hash.Add(place);
        }
    }

    // Things grow on other threads while the cells can be changed. So they get their own, made again only after a change.
    private (HeightField Height, ulong Fingerprint) CopyOf(LevelField field)
    {
        lock (_fields)
        {
            if (!_fields.TryGetValue(field, out var known) || known.Version != field.Version)
            {
                var cells = (Array)field.Cells.Clone();
                var hash = new Fingerprint();
                hash.Add(((ulong)field.Info.East << 32) | (uint)field.Info.South);
                hash.Add(field.Info.At);
                hash.Add(BitConverter.SingleToUInt32Bits(field.Info.CellSize));
                var bytes = MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(cells), Buffer.ByteLength(cells));
                var numbers = MemoryMarshal.Cast<byte, ulong>(bytes);
                foreach (var number in numbers)
                {
                    hash.Add(number);
                }

                foreach (var rest in bytes[(numbers.Length * sizeof(ulong))..])
                {
                    hash.Add(rest);
                }

                _fields.AddOrUpdate(field, known = new Copied(field.Version, new HeightField(new LevelField(field.Name, field.Info, cells, field.Default)), hash.Value));
            }

            return (known.Height, known.Fingerprint);
        }
    }

    private sealed record Copied(long Version, HeightField Height, ulong Fingerprint);

    private readonly record struct Ground(HeightField Height, Pose Frame, int Thing)
    {
        public SurfacePoint? Find(Vector3 point, Vector3 along)
        {
            return Height.Find(Frame.ToWorld((Double3)point).ToVector3(), along == Vector3.Zero ? along : Frame.DirectionToWorld(along).ToVector3()) is { } found
                ? new SurfacePoint(Frame.ToLocal((Double3)found.Position).ToVector3(), Frame.DirectionToLocal(found.Direction).ToVector3()) { Thing = Thing }
                : null;
        }
    }

    private static Pose Round(Pose pose)
    {
        var (p, r) = (pose.Position, pose.Rotation);
        // A rotation and its negative are the same one.
        var sign = r.W < 0 || (r.W == 0 && (r.X < 0 || (r.X == 0 && (r.Y < 0 || (r.Y == 0 && r.Z < 0))))) ? -1 : 1;
        return new Pose(new Vector3(To(p.X, PlaceStep), To(p.Y, PlaceStep), To(p.Z, PlaceStep)),
            new Quaternion(To(r.X * sign, TurnStep), To(r.Y * sign, TurnStep), To(r.Z * sign, TurnStep), To(r.W * sign, TurnStep)));

        // Plus zero, because there are two zeros.
        static float To(double value, double step)
        {
            return (float)(Math.Round(value / step) * step) + 0f;
        }
    }

    private readonly record struct Part(Shape Shape, Pose Place, int Thing);

    private sealed class Surface(ImmutableArray<Part> parts, ImmutableArray<Ground> grounds, ImmutableArray<Remembered> remembered) : ISurface
    {
        // Only a few things are under one object, but the brush asks about a whole level.
        private readonly Lazy<BoxTree> _tree = new(() => new BoxTree([.. parts.Select(part =>
            part.Shape.Bounds is { } box ? Box.Around(box.Corners().Select(corner => part.Place.ToWorld(corner))) : new Box(new Double3(1e30, 1e30, 1e30), new Double3(1e30, 1e30, 1e30)))]));

        public SurfacePoint? Find(Vector3 point, Vector3 along = default)
        {
            var direction = ((Double3)along).Normalized();
            var best = new Best();
            _tree.Value.Search(point, direction, () => best.Distance, index =>
            {
                var part = parts[index];
                var found = best;
                if (part.Shape.Find(part.Place.ToLocal(point), direction == Double3.Zero ? direction : part.Place.DirectionToLocal(direction), index, ref found))
                {
                    (found.Position, found.Direction) = (part.Place.ToWorld(found.Position), part.Place.DirectionToWorld(found.Direction).Normalized());
                    best = found;
                }
            });
            SurfacePoint? answer = double.IsFinite(best.Distance)
                ? new SurfacePoint(best.Position.ToVector3(), best.Direction.ToVector3()) { Thing = parts[best.From.Part].Thing }
                : null;
            foreach (var ground in grounds)
            {
                if (ground.Find(point, along) is { } on && ((Double3)on.Position - point).Length is var away && away < best.Distance)
                {
                    (answer, best.Distance) = (on, away);
                }
            }

            foreach (var one in remembered)
            {
                // The one that was deleted answers as it did then, when it is nearer.
                if (one.Find(point, along) is { } old && ((Double3)old.Position - point).Length is var distance && distance < best.Distance)
                {
                    (answer, best.Distance) = (old with { Thing = one.Thing }, distance);
                }
            }

            return answer;
        }
    }

    /// <summary>Answers for something that was deleted.</summary>
    private sealed class Remembered
    {
        private readonly Dictionary<(float, float, float, float, float, float), SurfacePoint?> _exact = [];
        private readonly ImmutableArray<SurfacePoint> _known;

        public Remembered(GoneThing gone, int thing)
        {
            Thing = thing;
            foreach (var (point, along, answer) in gone.Places)
            {
                _exact[(point.X, point.Y, point.Z, along.X, along.Y, along.Z)] = answer;
            }

            _known = [.. gone.Places.Select(place => place.Answer).OfType<SurfacePoint>()];
        }

        public int Thing
        {
            get;
        }

        public SurfacePoint? Find(Vector3 point, Vector3 along)
        {
            if (_exact.TryGetValue((point.X, point.Y, point.Z, along.X, along.Y, along.Z), out var answer))
            {
                return answer;
            }

            // Something new is asked, for example after a setting was changed. Around a place that is known it goes on flat.
            var nearest = (Distance: double.PositiveInfinity, Place: default(SurfacePoint));
            foreach (var place in _known)
            {
                var distance = ((Double3)place.Position - point).LengthSquared;
                if (distance < nearest.Distance)
                {
                    nearest = (distance, place);
                }
            }

            if (double.IsInfinity(nearest.Distance))
            {
                return null;
            }

            Double3 normal = nearest.Place.Direction;
            var way = Double3.Dot((Double3)nearest.Place.Position - point, normal);
            var direction = ((Double3)along).Normalized();
            if (direction == Double3.Zero)
            {
                return nearest.Place with { Position = (point + normal * way).ToVector3() };
            }

            var facing = Double3.Dot(normal, direction);
            return facing > 1e-6 ? nearest.Place with { Position = (point + direction * (way / facing)).ToVector3() } : null;
        }
    }
}
