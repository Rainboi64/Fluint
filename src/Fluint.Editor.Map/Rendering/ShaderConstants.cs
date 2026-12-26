//
// ShaderConstants.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal struct LineConstants
{
    public Matrix View;
    public Matrix Projection;
    public Vector4 Screen;
    public Vector4 Style;
    public Vector4 Short;
    public Vector4 Seam;
    public Vector4 Cut;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ThingConstants
{
    public Matrix View;
    public Matrix Projection;
    public Vector4 Screen;
    public Vector4 Style;
    public Vector4 Short;
    public Vector4 Eye;
    public Vector4 Light;
    public Vector4 Shades;
    public Vector4 Tint;
    public Vector4 First;
    public Vector4 Seam;
    public Vector4 Cut;
}

/// <summary>See <see cref="MapShaders.GroundVertex" />.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GroundConstants
{
    public Matrix View;
    public Matrix Projection;
    public Vector4 Place, Steps, Minor, Major, AxisX, AxisZ;
}

[StructLayout(LayoutKind.Sequential)]
internal struct HandConstants
{
    public ModelViewProjection Matrices;
    public Vector4 Tint;
    public Vector4 Cut;
}

/// <summary>For coloured triangles. The shader that comes with every backend only reads the matrices.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FaceConstants
{
    public ModelViewProjection Matrices;
    public Vector4 Cut;
}

/// <summary>See <see cref="MapShaders.SectionVertex" />.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SectionConstants
{
    public Matrix View;
    public Matrix Projection;
    public Vector4 Paper, Ink, Across, Along;
}

/// <summary>One tile of a ground, see <see cref="LookShaders.SurfaceVertex" />.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SurfaceConstants
{
    public Matrix View;
    public Matrix Projection;
    public Vector4 Grid, Tile, Count, Image, Tint, Cut;
}

/// <summary>See <see cref="LookShaders" />.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FrameConstants
{
    public Vector4 Right, Up, Forward, Eye, Size, Target, Light, Shade, Pane, Wire, Surface, Text, Accent;
    public Vector4 First;
    private readonly Vector4 _b, _c, _d, _e, _f, _g, _h;
}

/// <summary>The settings of a material that is a script, see <see cref="Layer.Scripts.ScriptShader" />, and after them the values of the level for what is no ground.</summary>
[InlineArray(LookShaders.MostScriptEntries)]
internal struct ScriptConstants
{
    private Vector4 _first;
}

/// <summary>The light of a level, see <see cref="LookShaders" />.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LightConstants
{
    public Vector4 Sun, SunColor, ShadowRight, ShadowTop, ShadowForward, AllShadows, NearShadows, Shades;
    public LampConstants Lamps;
}

/// <summary>Place and colour of every lamp.</summary>
[InlineArray(LookShaders.MostLamps * 2)]
internal struct LampConstants
{
    private Vector4 _first;
}
