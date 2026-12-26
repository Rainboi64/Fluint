//
// MaterialMatter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Values;

namespace Fluint.Layer.Levels.Materials;

/// <summary>What a material is like to the touch: how heavy it is, how it slides and how it bounces. For whatever is <see cref="Machines.Loose" /> and what it falls on.</summary>
/// <remarks>As with metal, a name alone says nothing: "steel" without a file is as heavy as everything else.</remarks>
/// <param name="Density">In kilograms per cubic metre. Water has 1000, and so has what says nothing.</param>
/// <param name="Friction">A block of it begins to slide on a slope of the same material whose rise is this part of its run: at 1 that is 45°.</param>
/// <param name="Bounciness">The part of its speed that is left after it has hit something. Of two materials the bouncier one counts.</param>
/// <param name="Rolling">What rolls on it is held back by this part of its weight. Of two materials the one that holds back more counts. Only parts of free machines feel it.</param>
[MaterialPart(Name, "How heavy it is, how it slides and how it bounces.")]
public readonly record struct MaterialMatter(
    [Value("How much a cubic metre weighs. Water has 1000, wood 600, brick 1900, steel 7850.", Min = 1, Max = 30000, Step = 10, Unit = "kg/m³")] float Density = 1000,
    [Value("How well it grips: 0 is wet ice, 0.6 wood on wood, 1 rubber.", Min = 0, Max = 2, Step = 0.01)] float Friction = 0.6f,
    [Value("How much of its speed is left after it hits something: 0 stays down, 1 comes back as high as it fell from.", Min = 0, Max = 1, Step = 0.01)] float Bounciness = 0,
    [Value("How much it holds back what rolls on it, as a part of the weight: 0.002 is steel on steel, 0.01 a tyre on a road, 0.2 loose sand.", Min = 0, Max = 1, Step = 0.001)] float Rolling = 0.01f)
{
    /// <summary>The name of the part in a file.</summary>
    public const string Name = "matter";

    /// <summary>What a material has that says nothing.</summary>
    public static MaterialMatter Usual => new(1000, 0.6f, 0);
}
