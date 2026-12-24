//
// MaterialTextures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What to draw a material with.</summary>
/// <param name="Image">Its image, or white.</param>
/// <param name="Bumps">The image of its bumps, or a flat one.</param>
/// <param name="Tint">The colour that the image is multiplied with.</param>
internal readonly record struct MaterialTexture(TextureView Image, TextureView Bumps, Vector4 Tint);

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

    public MaterialTextures(IGraphicsFactory factory, IMaterialPalette palette, IMaterialImages? images)
    {
        (_factory, _palette, _images) = (factory, palette, images);
        _white = Create(new ImagePixels(1, 1, [255, 255, 255, 255]));
        _flat = Create(new ImagePixels(1, 1, [128, 128, 255, 255]));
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
        return material.Length == 0 ? null : _images?.Find(material) ?? _images?.Find(material, MaterialImageKind.Normal);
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
            var pixels = Copied(_images?.Find(material)?.Pixels, skin?.Pixels);
            var bumps = Copied(_images?.Find(material, MaterialImageKind.Normal)?.Pixels, skin?.Bumps);
            if (isNew || isRecoloured || skin!.Pixels != pixels || skin.Bumps != bumps)
            {
                var color = pixels != null ? _palette.TintOf(document!, material) : _palette.ColorOf(document!, material);
                _skins[material] = new Skin(pixels, bumps, new Vector4(color.R, color.G, color.B, 255) / 255f);
                Version++;
            }
        }

        if (_textures.Count > 0)
        {
            var shown = _skins.Values.SelectMany(skin => new[] { skin.Pixels, skin.Bumps }).OfType<ImagePixels>().ToHashSet();
            foreach (var (pixels, texture) in _textures.Where(pair => !shown.Contains(pair.Key)).ToList())
            {
                texture.Dispose();
                _textures.Remove(pixels);
            }
        }

        return;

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
        return _skins.TryGetValue(material, out var skin) ? new MaterialTexture(ViewOf(skin.Pixels, _white), ViewOf(skin.Bumps, _flat), skin.Tint) : new MaterialTexture(_white.View, _flat.View, Vector4.One);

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

    private sealed record Skin(ImagePixels? Pixels, ImagePixels? Bumps, Vector4 Tint);
}
