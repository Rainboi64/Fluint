//
// ViewFrame.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Something for <see cref="MapRenderer" /> to do, in the order in which a look has asked for it.</summary>
/// <param name="Pass">A pass, or null.</param>
/// <param name="Cleared">A target to be emptied, or null. With neither, the ground is drawn.</param>
internal readonly record struct LookStep(LookPass? Pass, LookTarget? Cleared);

/// <summary>A target by its name and form. The picture has no form. A smooth one has several samples for every pixel.</summary>
internal sealed record LookTarget(string Name, Format? Format, float Part, bool IsSmooth = false, bool IsKept = false) : ILookTarget
{
    public static readonly LookTarget Picture = new("", null, 1);

    /// <summary>The depth buffer for what is not smooth in a view with a picture that is.</summary>
    public static readonly LookTarget PlainDepth = new("depth of what is not smooth", Fluint.Layer.Graphics.API.Format.D32Float, 1);

    /// <summary>What the lines of the editor are drawn into before they are laid over the picture.</summary>
    public static readonly LookTarget Ink = new("ink of the editor", Fluint.Layer.Graphics.API.Format.R8G8B8A8UNorm, 1);

    /// <summary>Whether only its depth is used.</summary>
    public bool IsDepth => Format is Fluint.Layer.Graphics.API.Format.D32Float;
}

/// <summary>Writes down what a look wants.</summary>
/// <param name="hasWalls">Whether there is light that goes from wall to wall, see <see cref="LightAroundOf" />.</param>
/// <param name="isFinished">Whether it is a finished picture, see <see cref="ViewLookAttribute.IsFinished" />. The usual lines are then drawn as a pass of the look, because the shaders of the editor know nothing about that.</param>
internal sealed class ViewFrame(MapView view, Vector2 size, float scale, bool isInside, float time, Palette palette, bool isFinished = false, bool showsHidden = false, bool isCrowded = false,
    PictureQuality quality = PictureQuality.Balanced, int round = 0, LevelLighting? lighting = null, float? exposure = null, bool hasWalls = true) : IViewFrame
{
    // As in MapShaders.LinePixel.
    private const string UsualLine = "out_color = vec4(color, strength * cover(v_span.z * 2.0));";

    private readonly List<LookStep> _steps = [];

    public IReadOnlyList<LookStep> Steps => _steps;

    /// <summary>Whether the picture is another one a moment later.</summary>
    public bool IsMoving
    {
        get;
        private set;
    }

    public MapView View => view;

    public Vector2 Size => size;

    public float Scale => scale;

    public bool IsInside => isInside;

    public bool ShowsHidden => showsHidden;

    public bool IsCrowded => isCrowded;

    public PictureQuality Quality => quality;

    public int Round => round;

    public LevelLighting Lighting => lighting ?? LevelLighting.Default;

    public float? Exposure => exposure;

    /// <summary>How often it is to be drawn in all.</summary>
    public int Rounds
    {
        get;
        private set;
    } = 1;

    public void Refine(int rounds)
    {
        Rounds = Math.Clamp(rounds, Rounds, 1024);
    }

    public ILookTarget Kept(string name, Format format = Format.R16G16B16A16Float)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return new LookTarget(name, format, 1, IsKept: true);
    }

    /// <summary>What cut faces look like: a sheet of paper in the colour of the pane, unless the look has said something else.</summary>
    public SectionStyle SectionStyle
    {
        get;
        private set;
    } = new(new Vector4(Palette.Rgb(palette.Pane), 1), new Vector4(Palette.Rgb(palette.Text), 1));

    public float Time
    {
        get
        {
            IsMoving = true;
            return time;
        }
    }

    public ILookTarget Picture => LookTarget.Picture;

    // How that is found out. Another way takes its place here.
    private static readonly IOpenness Openness = new CornerShade();

    private static readonly ISunlit Sunlit = new SoftSun();

    private static readonly ILightAround LightAround = new LightAround();

    private static readonly ILitMist LitMist = new SunRays();

    public Vector4 ColorOf(ThemeColor color)
    {
        return new Vector4(Palette.Rgb(palette.Of(color)), 1);
    }

    public ILookTarget Target(string name, Format format = Format.R8G8B8A8UNorm, float part = 1)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (part is not (> 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(part), part, "A target is at most as large as the view.");
        }

        return new LookTarget(name, format, part);
    }

    public ILookTarget SmoothTarget(string name, Format format = Format.R8G8B8A8UNorm)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return new LookTarget(name, format, 1, true);
    }

    /// <summary>
    ///     Whether the picture needs several samples for every pixel, because faces are drawn into it or with its depth. Faint faces all over each
    ///     other do not ask for them in a crowd: nobody sees the edge of one, and the lines over them need one sample too then, which is most of the time.
    /// </summary>
    public bool IsSmooth => _steps.Any(step => step.Pass is FacePass pass && IsInPicture(pass) && !(isCrowded && pass is { Test: LookDepth.Any, Blend: not LookBlend.Replace }));

    /// <summary>Whether a pass draws into the picture, or beside it into something smooth.</summary>
    public static bool IsInPicture(LookPass pass)
    {
        return pass.Into.Count == 0 || pass.Into.Cast<LookTarget>().Any(target => target.IsSmooth || target.Name.Length == 0);
    }

    public ILookTarget DepthTarget(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return new LookTarget(name, Format.D32Float, 1);
    }

    public ILookTarget OpennessOf(ILookTarget surfaces, ILookTarget? walls = null)
    {
        return Openness.Draw(this, surfaces, walls);
    }

    public ILookTarget LitMistOf(ILookTarget surfaces)
    {
        return LitMist.Draw(this, surfaces);
    }

    public ILookTarget? LightAroundOf(ILookTarget surfaces)
    {
        return hasWalls ? LightAround.Draw(this, surfaces) : null;
    }

    public ILookTarget SunlitOf(ILookTarget surfaces)
    {
        return Sunlit.Draw(this, surfaces);
    }

    public void Clear(ILookTarget target)
    {
        _steps.Add(new LookStep(null, (LookTarget)target));
    }

    public void DrawFaces(FacePass pass)
    {
        if (pass.Shader != null)
        {
            Add(pass);
            return;
        }

        var isLight = pass.Into is [LookTarget { Format: Format.R16G16B16A16Float or Format.R32G32B32A32Float }];
        foreach (var part in !isLight ? MaterialsLook.Faces : pass.Inputs.Count == 0 ? MaterialsLook.Lit : pass.Inputs.Count == 2 ? MaterialsLook.LitAsFound : pass.Inputs[2].Name == Rendering.LightAround.Found ? MaterialsLook.LitFromWalls : MaterialsLook.LitInMist)
        {
            // Glass is not among what that was found with. Only of the mist it takes what is behind it.
            Add(part with { Into = pass.Into, Inputs = isLight && (part.Which == LookFaces.Solid || (pass.Inputs.Count > 2 && pass.Inputs[2].Name != Rendering.LightAround.Found)) ? pass.Inputs : [] });
        }
    }

    public void DrawLines(LinePass pass)
    {
        Add(isFinished && pass.Shader == null ? pass with { Shader = UsualLine } : pass);
    }

    public void DrawScreen(ScreenPass pass)
    {
        if (pass.Shader == null)
        {
            throw new ArgumentException($"The pass '{pass.Name}' has no shader.");
        }

        Add(pass);
    }

    public void DrawGround()
    {
        if (!isFinished)
        {
            _steps.Add(default);
        }
    }

    public void StyleSection(SectionStyle style)
    {
        SectionStyle = style;
    }

    private void Add(LookPass pass)
    {
        // Said here, where the look can still be found in the message, and not by a graphics card.
        if (pass.Inputs.FirstOrDefault(input => input.Name.Length == 0 || pass.Into.Contains(input)) is { } wrong)
        {
            throw new ArgumentException($"The pass '{pass.Name}' reads {(wrong.Name.Length == 0 ? "the picture" : $"'{wrong.Name}'")}, which cannot be read here.");
        }

        if (pass.Into.Cast<LookTarget>().Any(target => target.IsDepth) || pass.Into.Cast<LookTarget>().Select(target => (target.Part, target.Name.Length == 0, target.IsSmooth)).Distinct().Count() > 1)
        {
            throw new ArgumentException($"The pass '{pass.Name}' draws into targets that do not go together.");
        }

        if (pass is FacePass { Depth: not null } && IsInPicture(pass))
        {
            throw new ArgumentException($"The pass '{pass.Name}' draws smooth faces, and those need the depth of the picture.");
        }

        if (pass is not ScreenPass && pass.Into.Cast<LookTarget>().Any(target => target.Part < 1))
        {
            throw new ArgumentException($"The pass '{pass.Name}' draws the level into a target that is smaller than the view. Only {nameof(ScreenPass)} can.");
        }

        _steps.Add(new LookStep(pass, null));
    }
}
