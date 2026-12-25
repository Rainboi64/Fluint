//
// IMaterialScripts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     The materials that a script calculates, see <see cref="Material.Script" />. Everything that draws or exports a level asks here,
///     as it asks <see cref="IMaterialImages" /> for images.
/// </summary>
/// <remarks>
///     <para>
///         They follow their files: ask again each time instead of keeping an answer. Compiling happens on another thread. Until
///         it is done, and as long as there is a mistake in the script, the last version that worked stays. One that never worked
///         is drawn in the plain values of its <see cref="MaterialSurface" />.
///     </para>
///     <para>Any thread may call this. What was made is kept in <see cref="LevelWorkspace.MaterialScripts" />, so this module can be replaced.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IMaterialScripts : IModule
{
    /// <summary>Another number whenever any of them became ready or changed. There is no event.</summary>
    long Version
    {
        get;
    }

    /// <summary>The newest version that works, as far as it is known now. Never waits.</summary>
    /// <returns>Null when the material has no script, or none that ever worked.</returns>
    MaterialScript? Find(string material);

    /// <summary>Like <see cref="Find" />, but waits for the file as it is now. For pictures and checks, not for a frame.</summary>
    MaterialScript? Load(string material);

    /// <summary>What is wrong with the script of a material and its settings. Waits.</summary>
    IReadOnlyList<ScriptProblem> ProblemsOf(string material);

    /// <summary>What is wrong with those that a level uses, in sentences.</summary>
    /// <param name="document">The level.</param>
    /// <param name="waits">Whether to wait for those that are not compiled yet. Otherwise they count as good.</param>
    IReadOnlyList<string> ProblemsIn(LevelDocument document, bool waits = false);

    /// <summary>Calculates points in .NET, with the same version as <see cref="Load" />.</summary>
    /// <param name="material">The material.</param>
    /// <param name="points">The points.</param>
    /// <param name="looks">Gets one for each point.</param>
    /// <param name="valueOf">Says what a value of the level is at a place, as for <see cref="ScriptLooks" />.</param>
    /// <returns>False when the material has no script that works.</returns>
    bool Calculate(string material, ReadOnlySpan<ScriptPoint> points, Span<ScriptLook> looks, Func<string, Vector3, double?>? valueOf = null);
}

/// <summary>What a script makes of a material. Only text and numbers. Two are equal when they look the same.</summary>
/// <param name="Path">The script.</param>
/// <param name="Shader">For a graphics card. Materials with the same script share it.</param>
/// <param name="Settings">The values for <see cref="ScriptShader.Settings" />.</param>
/// <param name="Average">
///     What it looks like on the whole, without images and script. For whatever cannot show more: looks that draw everything in one
///     colour, small previews, and other programs.
/// </param>
public sealed record MaterialScript(string Path, ScriptShader Shader, ImmutableArray<Vector4> Settings, MaterialSurface Average)
{
    public bool Equals(MaterialScript? other)
    {
        return other != null && Path == other.Path && Shader.Text == other.Shader.Text && Shader.Images.AsSpan().SequenceEqual(other.Shader.Images.AsSpan())
               && Settings.AsSpan().SequenceEqual(other.Settings.AsSpan()) && Average == other.Average;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Path, Shader.Text, Average);
    }
}

/// <summary>What the settings of a script are in one material: <c>"settings": { "Rust": 0.7 }</c>.</summary>
/// <remarks>Which there are, the script says and not a struct. So this is the only part whose values <see cref="MaterialPartInfo" /> does not list.</remarks>
[MaterialPart(Name, "What the settings of its script are.")]
public readonly record struct MaterialSettings(PropertyMap Values)
{
    /// <summary>The name of the part in a file.</summary>
    public const string Name = "settings";

    /// <summary>By the name of the setting, as JSON.</summary>
    public PropertyMap Values
    {
        get => field ?? PropertyMap.Empty;
        init;
    } = Values;
}

/// <summary>
///     What an object sets differently from the materials on it: a setting counts for every script on its faces that has one with this
///     name. A script that runs on an object can change it while the level plays.
/// </summary>
/// <remarks>
///     This is the contract between scripts that act and scripts that are materials. It never leads to another shader: only the
///     numbers in <see cref="MaterialScript.Settings" /> are others, see <see cref="On" />.
/// </remarks>
[Component("fluint.surface-settings")]
public readonly record struct SurfaceSettings(PropertyMap Values)
{
    /// <summary>By the name of the setting, as JSON.</summary>
    public PropertyMap Values
    {
        get => field ?? PropertyMap.Empty;
        init;
    } = Values;

    /// <summary>The numbers of a material on this object.</summary>
    public ImmutableArray<Vector4> On(MaterialScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var settings = script.Settings;
        for (var i = 0; i < script.Shader.Settings.Length; i++)
        {
            if (Values[script.Shader.Settings[i].Name] is { } json && ScriptTypes.Read(script.Shader.Settings[i].Type, json) is { } value)
            {
                settings = settings.SetItem(i, ScriptSurfaces.ToShader(value));
            }
        }

        return settings;
    }
}
