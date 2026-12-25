//
// ScriptSurfaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Scripts;

/// <summary>
///     The end of a script that says what something looks like. Such a script has no events. It is one calculation that is done anew
///     for every point that somebody sees: it begins at the box <c>point</c>, and what it finds out goes into the box <c>surface</c>.
/// </summary>
/// <remarks>
///     To a compiler this is a function like any other, <see cref="CheckedScript.Surface" />: the outputs of <c>point</c> are what it
///     takes, the inputs of <c>surface</c> what it gives. White wires, functions and loops work in it. The same point always looks the
///     same, so there is no chance in it: that is what <see cref="ScriptOperation.Noise" /> is for.
/// </remarks>
public static class ScriptSurfaces
{
    /// <summary>What the function is called that a surface is. No function of a file can have this name.</summary>
    public const string Function = "";

    /// <summary>What is known about a point.</summary>
    public static ImmutableArray<ScriptPin> Takes
    {
        get;
    } =
    [
        new("at", "place", null, "Where the point is in the level."),
        new("on", "place", null, "Where it is on its face, in metres: east is to the right on the face, up is up on it. It stays with what is moved."),
        new("facing", "place", null, "Where the face looks, one metre long: up is 1 on a floor, 0 on a wall and -1 on a ceiling."),
        new("time", "number", null, "In seconds. A surface that uses it is drawn again and again.")
    ];

    /// <summary>What it looks like there. The names are those of <see cref="Levels.Materials.MaterialSurface" />.</summary>
    public static ImmutableArray<ScriptInput> Gives
    {
        get;
    } =
    [
        new("color", "color", "The colour.") { Default = "\"#bcbcbc\"" },
        new("roughness", "number", "How rough it is: 0 is a mirror, 1 is plaster.") { Default = "1", Min = 0, Max = 1 },
        new("metalness", "number", "Whether it is metal, which only mirrors, in its own colour: 1 is steel, 0 is everything else.") { Default = "0", Min = 0, Max = 1 },
        new("bumps", "number", "How far it stands out here, in metres. Only the light sees that: the shape stays as it is.") { Default = "0", Min = -1, Max = 1 },
        new("glow", "number", "How much it glows in its colour: 1 is as bright as a white wall in the sun.") { Default = "0", Min = 0, Max = 100 },
        new("transparency", "number", "How see-through it is: 0 is a wall, 1 is clear glass.") { Default = "0", Min = 0, Max = 1 }
    ];

    /// <summary>The two boxes as whoever draws a script sees them.</summary>
    public static IEnumerable<ScriptBoxInfo> Boxes =>
    [
        new(ScriptKinds.Point, "Where a surface begins: a point of a face that somebody sees. A script with it is a material.", Array.Empty<ScriptInput>(), Takes.ToArray(), [""], false, false),
        new(ScriptKinds.Surface, "What it looks like at this point. A script with it is a material.", Gives.ToArray(), Array.Empty<ScriptPin>(), Array.Empty<string>(), false, false)
    ];

    /// <summary>Whether a script says what something looks like.</summary>
    public static bool IsSurface(ScriptDocument script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return script.Boxes.Any(box => box.Kind is ScriptKinds.Surface or ScriptKinds.Point);
    }

    /// <summary>A value as shaders have it: a number and a truth in the first of four, a colour in the first three.</summary>
    public static Vector4 ToShader(object value)
    {
        return value switch
        {
            ScriptColor color => new Vector4(color.Red, color.Green, color.Blue, 0),
            Pose place => new Vector4(place.Position, 0),
            bool truth => new Vector4(truth ? 1 : 0, 0, 0, 0),
            int whole => new Vector4(whole, 0, 0, 0),
            double number => new Vector4((float)number, 0, 0, 0),
            _ => Vector4.Zero
        };
    }
}

/// <summary>A point that a surface is calculated for. See <see cref="ScriptSurfaces.Takes" />. What it reads of the level is asked for by <see cref="At" />.</summary>
public readonly record struct ScriptPoint(Vector3 At, Vector2 On, Vector3 Facing, double Time = 0);

/// <summary>What a point looks like. See <see cref="ScriptSurfaces.Gives" />.</summary>
public readonly record struct ScriptLook(ScriptColor Color, double Roughness = 1, double Metalness = 0, double Bumps = 0, double Glow = 0, double Transparency = 0);

/// <summary>
///     Turns the surface of a checked script into the text of a shader. It is the second compiler beside the one for .NET, and both
///     only read <see cref="CheckedScript" />. Replace it to have other shaders.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptShaders : IModule
{
    /// <param name="script">One with a <see cref="CheckedScript.Surface" />.</param>
    /// <param name="problems">What a graphics card cannot do, with the box that wants it.</param>
    /// <returns>Null when there is an error. Nothing of the script is in it, so it can be kept.</returns>
    ScriptShader? Compile(CheckedScript script, out IReadOnlyList<ScriptProblem> problems);
}

/// <summary>The surface of a script for a graphics card. Only text and numbers.</summary>
/// <remarks>
///     Two scripts with the same <see cref="Text" /> can share one shader. Settings are not in it, so another value never leads to
///     another shader.
/// </remarks>
/// <param name="Text">
///     GLSL without a <c>#version</c>. It has the function <c>void script_surface(vec3 at, vec3 on, vec3 facing, float time, out vec3 color,
///     out float roughness, out float metalness, out float bumps, out float glow, out float transparency)</c>. The colour is an amount
///     of light. Every other name in it starts with <c>script_</c>. Whoever uses it declares before it the array
///     <c>vec4 script_settings[]</c>, the array <c>float script_shared[]</c> with what <see cref="Shared" /> are at the point, and for each image a <c>sampler2D script_image0</c>, <c>script_image1</c> and so on, that repeats.
/// </param>
/// <param name="Settings">The settings by their place in the array. See <see cref="ScriptSurfaces.ToShader" />.</param>
/// <param name="Images">Paths of pictures in the project, by their number.</param>
public sealed record ScriptShader(string Text, ImmutableArray<ScriptShaderSetting> Settings, ImmutableArray<string> Images)
{
    /// <summary>How many settings a surface can have.</summary>
    public const int MostSettings = 32;

    /// <summary>How many images a surface can have.</summary>
    public const int MostImages = 4;

    /// <summary>How many values of the level a surface can read.</summary>
    public const int MostShared = 8;

    /// <summary>The values of the level that it reads, by their place in the array. What has no such value is given their default.</summary>
    public ImmutableArray<ScriptShaderValue> Shared
    {
        get;
        init;
    } = [];

    /// <summary>Whether it changes all the time.</summary>
    public bool UsesTime
    {
        get;
        init;
    }

    /// <summary>Whether anything leads to its bumps.</summary>
    public bool HasBumps
    {
        get;
        init;
    }

    /// <summary>Whether it may be see-through somewhere.</summary>
    public bool IsSeeThrough
    {
        get;
        init;
    }
}

/// <param name="Name">Its name.</param>
/// <param name="Type">Its type.</param>
/// <param name="Default">What it is when nobody says anything, as in <see cref="ScriptSurfaces.ToShader" />.</param>
public sealed record ScriptShaderSetting(string Name, ScriptType Type, Vector4 Default);

/// <param name="Name">The name of the value.</param>
/// <param name="Default">What it is where nobody has it. A truth is 1 or 0.</param>
/// <param name="IsPerCell">Whether every cell of a grid has one, or the level one for all.</param>
public sealed record ScriptShaderValue(string Name, float Default, bool IsPerCell);

/// <summary>Calculates surfaces in .NET: for pictures without a graphics card, for exports, and to compare.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptSurfaces : IModule
{
    /// <param name="script">One with a <see cref="CheckedScript.Surface" />.</param>
    /// <param name="settings">Values for its settings as JSON, checked before. The others have their defaults.</param>
    /// <param name="imageOf">Gives the picture at a path, or null when it is not there. Such a picture is white.</param>
    /// <returns>It holds code of modules, so do not keep it longer than those stay. Many threads can use it at once.</returns>
    /// <exception cref="ScriptException">It becomes too much code.</exception>
    ScriptLooks Compile(CheckedScript script, PropertyMap settings, Func<string, ImagePixels?> imageOf);
}

/// <summary>Calculates what many points look like. There are as many looks as points.</summary>
/// <param name="points">The points.</param>
/// <param name="looks">Gets one for each.</param>
/// <param name="valueOf">Says what a value of the level is at a place, or null where nobody has it. Without this they all have their default.</param>
/// <exception cref="ScriptException">A box failed, or it takes too many steps.</exception>
public delegate void ScriptLooks(ReadOnlySpan<ScriptPoint> points, Span<ScriptLook> looks, Func<string, Vector3, double?>? valueOf = null);
