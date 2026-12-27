//
// LevelLighting.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Layer.Levels.Lights;

/// <summary>What an entity of the class <c>sun</c> has. Where the light goes to is the direction that the entity looks to.</summary>
/// <param name="Intensity">See its description.</param>
/// <param name="Color">See its description.</param>
/// <param name="Size">See its description.</param>
public sealed record SunLight(
    [Value("How bright it is. 1 makes white paper that faces it as bright as the screen can.", Title = "Strength", Min = 0, Max = 20, Step = 0.05)] float Intensity = 1,
    [Value("The colour of its light. White when nothing is said.")] MaterialColor? Color = null,
    [Value("How large it is in the sky, in degrees. The larger, the softer the shadows far from what throws them. The real one has half a degree, and thin clouds make it look larger.", Title = "Size", Min = 0, Max = 20, Step = 0.1)] float Size = LevelSun.UsualSize);

/// <summary>What an entity of the class <c>light</c> has. It shines to all sides.</summary>
/// <param name="Intensity">See its description.</param>
/// <param name="Color">See its description.</param>
public sealed record LampLight(
    [Value("How bright it is. 1 lights something one metre away like a sun of strength 1, and at two metres a quarter of that.", Title = "Strength", Min = 0, Max = 10000, Step = 0.1)] float Intensity = 1,
    [Value("The colour of its light. White when nothing is said.")] MaterialColor? Color = null);

/// <summary>What an entity of the class <c>sky</c> has. It is the air around the level: the sun colours it and is coloured by it. Where the entity is does not matter.</summary>
/// <param name="Strength">See its description.</param>
/// <param name="Haze">See its description.</param>
public sealed record SkyLight(
    [Value("How bright it is. 1 is as bright as the real one beside the sun of the level.", Min = 0, Max = 20, Step = 0.05)] float Strength = 1,
    [Value("How much dust and water is in the air. 0 is dark and clear as on a high mountain, 1 a usual day, 5 a white one.", Min = 0, Max = 10, Step = 0.1)] float Haze = 1);

/// <summary>What an entity of the class <c>mist</c> has. The mist is everywhere, thickest where the entity is and below, and thinner above.</summary>
/// <param name="Distance">See its description.</param>
/// <param name="Height">See its description.</param>
/// <param name="Color">See its description.</param>
public sealed record MistAir(
    [Value("How far one can see in it, in metres. What is farther away is hardly there any more.", Min = 1, Max = 10000, Step = 1, Unit = "m")] float Distance = 80,
    [Value("Every so many metres above its place there is only a third of it.", Min = 0.1, Max = 1000, Step = 0.5, Unit = "m")] float Height = 6,
    [Value("Its own colour. White takes that of the light in it.")] MaterialColor? Color = null);

/// <summary>The mist as somebody calculates with it.</summary>
/// <param name="Thick">How much a metre of it takes away where it is thickest.</param>
/// <param name="Bottom">Up to here it is thickest.</param>
/// <param name="Height">Every so many metres above that there is only a third of it (1/e).</param>
/// <param name="Color">Its colour as amounts of light.</param>
public readonly record struct LevelMist(float Thick, float Bottom, float Height, Vector3 Color);

/// <summary>The sun as somebody calculates with it.</summary>
/// <param name="Towards">The direction from the level to the sun, with the length 1.</param>
/// <param name="Color">Its strength in red, green and blue, as amounts of light and not as the numbers of a screen.</param>
/// <param name="Size">How large it is in the sky, in degrees.</param>
public readonly record struct LevelSun(Vector3 Towards, Vector3 Color, float Size = LevelSun.UsualSize)
{
    /// <summary>When nothing is said.</summary>
    public const float UsualSize = 1.5f;

    /// <summary>For a level that has none: plain white, from above and a little to the south-east.</summary>
    public static LevelSun Default
    {
        get;
    } = new(Vector3.Normalize(new Vector3(0.45f, 1, 0.65f)), Vector3.One);
}

/// <summary>A light that shines to all sides.</summary>
/// <param name="Position">Where it is.</param>
/// <param name="Color">Its strength one metre away, as in <see cref="LevelSun" />. It falls with the square of the distance.</param>
public readonly record struct LevelLamp(Vector3 Position, Vector3 Color);

/// <summary>All the light that a level has.</summary>
/// <param name="Sun">The sun. There is always one, see <see cref="HasOwnSun" />.</param>
/// <param name="HasOwnSun">Whether somebody has put it into the level. Otherwise it is <see cref="LevelSun.Default" />.</param>
/// <param name="Lamps">All other lights, also those in copies of prefabs.</param>
/// <param name="Sky">The sky, or null when there is none. Then everything around is grey.</param>
/// <param name="Mist">The mist, or null when the air is clear.</param>
public sealed record LevelLighting(LevelSun Sun, bool HasOwnSun, IReadOnlyList<LevelLamp> Lamps, SkyLight? Sky = null, LevelMist? Mist = null)
{
    /// <summary>The class of the entity that is the mist. Of several that are not hidden the oldest counts.</summary>
    public const string MistClass = "mist";

    /// <summary>The class of the entity that is the sky. Of several that are not hidden the oldest counts.</summary>
    public const string SkyClass = "sky";

    /// <summary>The class of the entity that is the sun. Of several that are not hidden the oldest counts.</summary>
    public const string SunClass = "sun";

    /// <summary>The class of an entity that shines to all sides.</summary>
    public const string LampClass = "light";

    /// <summary>What a level without any light of its own has.</summary>
    public static LevelLighting Default
    {
        get;
    } = new(LevelSun.Default, false, []);

    /// <summary>What those classes have.</summary>
    public static IReadOnlyList<EntityForm> Forms
    {
        get;
    } = [new EntityForm(SunClass, typeof(SunLight)) { HasDirection = true, StartsAbove = true, FirstRotation = new Vector3(-50, 35, 0) }, new EntityForm(LampClass, typeof(LampLight)), new EntityForm(SkyClass, typeof(SkyLight)) { StartsAbove = true }, new EntityForm(MistClass, typeof(MistAir))];
}
