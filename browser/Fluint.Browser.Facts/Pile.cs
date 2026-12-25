//
// Pile.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using BepuUtilities.Memory;

namespace Fluint.Browser.Facts;

/// <summary>Boxes that fall on a heap, with the rounds that <c>Fluint.Machines.Bodies</c> uses.</summary>
internal static class Pile
{
    public static string Run(int bodies, int steps)
    {
        using var pool = new BufferPool();
        using var simulation = Simulation.Create(pool, new Contacts(), new Falling(), new SolveDescription(8, 1));
        simulation.Statics.Add(new StaticDescription(new Vector3(0, -0.5f, 0), simulation.Shapes.Add(new Box(200, 1, 200))));
        var box = new Box(0.5f, 0.5f, 0.5f);
        var (shape, inertia) = (simulation.Shapes.Add(box), box.ComputeInertia(1));
        for (var i = 0; i < bodies; i++)
        {
            simulation.Bodies.Add(BodyDescription.CreateDynamic(new Vector3(i % 10 * 0.52f, 0.26f + i / 100 * 0.52f, i / 10 % 10 * 0.52f), inertia, new CollidableDescription(shape, 0.1f), new BodyActivityDescription(-1)));
        }

        for (var i = 0; i < 20; i++)
        {
            simulation.Timestep(1 / 60f); // Until everything touches and all code was run once.
        }

        var began = Stopwatch.GetTimestamp();
        for (var i = 0; i < steps; i++)
        {
            simulation.Timestep(1 / 60f);
        }

        var time = Stopwatch.GetElapsedTime(began).TotalMilliseconds / steps;
        var height = simulation.Bodies.GetBodyReference(new BodyHandle(bodies - 1)).Pose.Position.Y;
        return FormattableString.Invariant($"{time:0.000} ms per step, the last box is at {height:0.00} m");
    }

    private struct Falling : IPoseIntegratorCallbacks
    {
        private Vector3Wide _gravity;

        public readonly AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;

        public readonly bool AllowSubstepsForUnconstrainedBodies => false;

        public readonly bool IntegrateVelocityForKinematics => false;

        public readonly void Initialize(Simulation simulation)
        {
        }

        public void PrepareForIntegration(float dt)
        {
            _gravity = Vector3Wide.Broadcast(new Vector3(0, -9.81f, 0) * dt);
        }

        public readonly void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide localInertia, Vector<int> integrationMask, int workerIndex,
            Vector<float> dt, ref BodyVelocityWide velocity)
        {
            velocity.Linear += _gravity;
        }
    }

    private struct Contacts : INarrowPhaseCallbacks
    {
        public readonly void Initialize(Simulation simulation)
        {
        }

        public readonly bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin)
        {
            return a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic;
        }

        public readonly bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB)
        {
            return true;
        }

        public readonly bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold, out PairMaterialProperties material)
            where TManifold : unmanaged, IContactManifold<TManifold>
        {
            material = new PairMaterialProperties(0.6f, 2, new SpringSettings(30, 1));
            return true;
        }

        public readonly bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB, ref ConvexContactManifold manifold)
        {
            return true;
        }

        public readonly void Dispose()
        {
        }
    }
}
