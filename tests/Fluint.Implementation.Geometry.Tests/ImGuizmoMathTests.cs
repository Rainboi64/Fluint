using System;
using Fluint.Editor.Base.Gizmos.ImGuizmo;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class ImGuizmoMathTests
{
    private static Matrix MakeVP()
    {
        var view = Matrix.LookAtRH(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY);
        var proj = Matrix.PerspectiveFovRH((float)(Math.PI / 3), 1f, 0.1f, 100f);
        return view * proj;
    }

    [Fact]
    public void WorldToScreen_OriginMapsToViewportCenter()
    {
        var vp     = MakeVP();
        var vpSize = new Vector2(800, 600);
        var vpPos  = Vector2.Zero;
        var s      = ImGuizmoMath.WorldToScreen(Vector3.Zero, vp, vpPos, vpSize);
        Assert.Equal(400f, s.X, precision: 0);
        Assert.Equal(300f, s.Y, precision: 0);
    }

    [Fact]
    public void IntersectRayPlane_RayAlongZHitsXYPlane()
    {
        var plane = new Vector4(0, 0, 1, 0);
        var t = ImGuizmoMath.IntersectRayPlane(new Vector3(0, 0, 5), new Vector3(0, 0, -1), plane);
        Assert.Equal(5f, t, precision: 4);
    }

    [Fact]
    public void IntersectRayPlane_ParallelRay_ReturnsNegative()
    {
        var plane = new Vector4(0, 0, 1, 0);
        var t = ImGuizmoMath.IntersectRayPlane(new Vector3(0, 0, 1), new Vector3(1, 0, 0), plane);
        Assert.True(t < 0f);
    }

    [Fact]
    public void ComputeScreenFactor_IsPositive()
    {
        var sf = ImGuizmoMath.ComputeScreenFactor(Vector3.Zero, MakeVP(), new Vector2(800, 600));
        Assert.True(sf > 0f);
    }

    [Fact]
    public void PointOnSegment_ClampsToBothEnds()
    {
        var closest = ImGuizmoMath.PointOnSegment(new Vector2(-1, 0), new Vector2(0, 0), new Vector2(10, 0));
        Assert.Equal(0f, closest.X, precision: 4);
        Assert.Equal(0f, closest.Y, precision: 4);
    }
}
