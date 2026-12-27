//
// MaterialTextures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What to draw a material with.</summary>
/// <param name="Image">Its image, or white.</param>
/// <param name="Bumps">The image of its bumps, or a flat one.</param>
/// <param name="Tint">The colour that the image is multiplied with.</param>
/// <param name="Script">What calculates it instead of an image, or null.</param>
internal readonly record struct MaterialTexture(TextureView Image, TextureView Bumps, Vector4 Tint, DrawnScript? Script = null);

/// <summary>A material that is a script, as it is drawn.</summary>
/// <param name="Wanted">The newest version.</param>
internal sealed class DrawnScript(MaterialScript wanted)
{
    public MaterialScript Wanted
    {
        get;
        set;
    } = wanted;

    /// <summary>The last version that was really drawn. It stays until the shader of the newest one is ready.</summary>
    public MaterialScript? Last
    {
        get;
        set;
    }

    /// <summary>All versions that are still needed, the newest first.</summary>
    public IEnumerable<MaterialScript> Versions => Last == null || ReferenceEquals(Last, Wanted) ? [Wanted] : [Wanted, Last];
}

/// <summary>The images of materials on the graphics card: those that the level shows, and no others.</summary>
/// <remarks>As long as an image is not there, and when it cannot be read, its material has a white texture and its colour.</remarks>
internal sealed class MaterialTextures : IDisposable
{
    // What one frame may copy. A large image alone is more, so then it is one per frame and the window goes on.
    private const int MostBytes = 8 << 20;

    private readonly IGraphicsFactory _factory;
    private readonly IMaterialImages? _images;
    private readonly IMaterialPalette _palette;
    private readonly Dictionary<string, Skin> _skins = new(StringComparer.Ordinal);
    private readonly Dictionary<ImagePixels, ITexture> _textures = [];
    private readonly ITexture _flat;
    private readonly ITexture _white;
    private readonly IMaterialScripts? _scripts;

    public MaterialTextures(IGraphicsFactory factory, IMaterialPalette palette, IMaterialImages? images, IMaterialScripts? scripts = null)
    {
        (_factory, _palette, _images, _scripts) = (factory, palette, images, scripts);
        _white = Create(new ImagePixels(1, 1, [255, 255, 255, 255]));
        _flat = Create(new ImagePixels(1, 1, [128, 128, 255, 255]));
    }

    /// <summary>
    ///     What materials that are scripts have instead of an image: one of a metre by a metre. So whatever sorts faces by their image sorts those as
    ///     well, and their places in it are metres.
    /// </summary>
    public static MaterialImage Calculated
    {
        get;
    } = new("", 1, 1, null, null);

    /// <summary>The scripts that something is drawn with.</summary>
    public IEnumerable<DrawnScript> Scripts => _skins.Values.Select(skin => skin.Script).OfType<DrawnScript>();

    /// <summary>What a material is on the whole when a script calculates it, or null.</summary>
    public MaterialSurface? AverageOf(string material)
    {
        return _scripts?.Find(material)?.Average;
    }

    /// <summary>The colour that the image of a material has from far away, or null as long as there is none.</summary>
    public (byte R, byte G, byte B)? ColorOf(string material)
    {
        return _scripts?.Find(material) != null ? null : _images?.Find(material)?.Pixels?.Average;
    }

    /// <summary>Another number whenever <see cref="ColorOf" /> may say something else.</summary>
    public long ColorVersion => _images?.Version ?? 0;

    /// <summary>The picture at a path that a script looks into. White as long as it is not there.</summary>
    public TextureView PictureOf(string path)
    {
        return (_images?.FindPicture(path).Pixels is { } pixels && _textures.TryGetValue(pixels, out var texture) ? texture : _white).View;
    }

    /// <summary>Another number whenever something is to be drawn differently.</summary>
    public int Version
    {
        get;
        private set;
    }

    /// <summary>How many images are on the graphics card. For tests.</summary>
    public int Count => _textures.Count;

    /// <summary>The image of a material, or that of its bumps when it has only that, or null when it has none and is drawn in its colour.</summary>
    public MaterialImage? ImageOf(string material)
    {
        return material.Length == 0 ? null : _scripts?.Find(material) != null ? Calculated : _images?.Find(material) ?? _images?.Find(material, MaterialImageKind.Normal);
    }

    /// <summary>Follows the images, once per frame.</summary>
    /// <param name="document">Decides on the colours.</param>
    /// <param name="used">The materials with an image that the level shows.</param>
    /// <param name="isRecoloured">Whether the colours may be others than in the last frame.</param>
    public void Update(LevelDocument? document, IReadOnlySet<string> used, bool isRecoloured)
    {
        foreach (var gone in _skins.Keys.Where(material => document == null || !used.Contains(material)).ToList())
        {
            _skins.Remove(gone);
            Version++;
        }

        var copied = 0;
        foreach (var material in used.Where(_ => document != null))
        {
            var isNew = !_skins.TryGetValue(material, out var skin);
            if (_scripts?.Find(material) is { } script)
            {
                var pictures = script.Shader.Images.Select((path, i) => Copied(_images?.FindPicture(path).Pixels, skin?.Pictures.ElementAtOrDefault(i))).ToArray();
                if (isNew || isRecoloured || skin!.Script == null || !ReferenceEquals(skin.Script.Wanted, script) || !skin.Pictures.SequenceEqual(pictures))
                {
                    var drawn = skin?.Script ?? new DrawnScript(script);
                    drawn.Wanted = script;
                    _skins[material] = new Skin(null, null, Color(_palette.TintOf(document!, material)), drawn, pictures);
                    Version++;
                }

                continue;
            }

            var pixels = Copied(_images?.Find(material)?.Pixels, skin?.Pixels);
            var bumps = Copied(_images?.Find(material, MaterialImageKind.Normal)?.Pixels, skin?.Bumps);
            if (isNew || isRecoloured || skin!.Script != null || skin.Pixels != pixels || skin.Bumps != bumps)
            {
                var color = pixels != null ? _palette.TintOf(document!, material) : _palette.ColorOf(document!, material);
                _skins[material] = new Skin(pixels, bumps, Color(color), null, []);
                Version++;
            }
        }

        if (_textures.Count > 0)
        {
            var shown = _skins.Values.SelectMany(skin => skin.Pictures.Append(skin.Pixels).Append(skin.Bumps)).OfType<ImagePixels>().ToHashSet();
            foreach (var (pixels, texture) in _textures.Where(pair => !shown.Contains(pair.Key)).ToList())
            {
                texture.Dispose();
                _textures.Remove(pixels);
            }
        }

        return;

        static Vector4 Color(MaterialColor color)
        {
            return new Vector4(color.R, color.G, color.B, 255) / 255f;
        }

        ImagePixels? Copied(ImagePixels? pixels, ImagePixels? before)
        {
            if (pixels == null || _textures.ContainsKey(pixels))
            {
                return pixels;
            }

            if (copied > 0 && copied + pixels.Data.Length > MostBytes)
            {
                return before; // Its turn comes with one of the next frames. What was there before stays so long.
            }

            _textures.Add(pixels, Create(pixels));
            copied += pixels.Data.Length;
            return pixels;
        }
    }

    public MaterialTexture Of(string material)
    {
        return _skins.TryGetValue(material, out var skin) ? new MaterialTexture(ViewOf(skin.Pixels, _white), ViewOf(skin.Bumps, _flat), skin.Tint, skin.Script) : new MaterialTexture(_white.View, _flat.View, Vector4.One);

        TextureView ViewOf(ImagePixels? pixels, ITexture other)
        {
            return (pixels == null ? other : _textures[pixels]).View;
        }
    }

    public void Dispose()
    {
        foreach (var texture in _textures.Values)
        {
            texture.Dispose();
        }

        _white.Dispose();
        _flat.Dispose();
    }

    private ITexture Create(ImagePixels pixels)
    {
        using var textures = _factory.CreateTextureFactory();
        var texture = textures.CreateTexture(pixels.Width, pixels.Height, Format.R8G8B8A8UNorm);
        texture.SetData(pixels.Data);
        return texture;
    }

    private sealed record Skin(ImagePixels? Pixels, ImagePixels? Bumps, Vector4 Tint, DrawnScript? Script, ImagePixels?[] Pictures);
}
