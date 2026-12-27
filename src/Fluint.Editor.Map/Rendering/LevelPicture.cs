//
// LevelPicture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The renderer of the editor without the editor.</summary>
public sealed class LevelPicture : ILevelPicture
{
    private readonly MapRenderer _renderer;
    private readonly MapScene _scene;
    private readonly Palette _palette;
    private readonly IMaterialScripts? _scripts;
    private long _scriptVersion;

    public LevelPicture(ModulePacket packet, IGraphicsFactory factory, IMaterialPalette materials, ISolidTriangulator triangulator, IMaterialImages? images = null,
        IMaterials? library = null, ILevelLights? lights = null, IMaterialScripts? scripts = null, ITheme? theme = null, ILogger? logger = null)
    {
        _scripts = scripts;
        _palette = new Palette(theme?.Current ?? new ThemeValues());
        var forms = packet.ViewInstances<IReadOnlyList<EntityForm>>(modules => [.. modules.OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms)]);
        _scene = new MapScene(triangulator) { FormOf = name => forms.Value.FirstOrDefault(form => form.ClassName == name) };
        var looks = packet.ViewInstances<IReadOnlyList<ViewLookEntry>>(ViewLooks.Among);
        _renderer = new MapRenderer(factory, materials, _palette, images, library, lights, scripts)
        {
            Looks = () => looks.Value,
            Failed = (look, exception) => logger?.Warning("[{0}] The look {1} cannot be drawn: {2}", "Picture", look.Name, exception.Message),
            ScriptFailed = (script, exception) => logger?.Warning("[{0}] The script {1} cannot be drawn: {2}", "Picture", script, exception.Message)
        };
    }

    public TextureView Draw(LevelDocument level, MapView view, Vector2 scale, string look = ViewLooks.Materials)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(view);
        if (_scripts?.Version is { } made && made != _scriptVersion)
        {
            _scriptVersion = made;
            _scene.NoticeMaterials();
        }

        _scene.Update(level);
        _renderer.Update(_scene, _palette, [], [], default);
        TextureView picture;
        do
        {
            picture = _renderer.Draw(view, scale, 1, look);
        } while (_renderer.IsRefining(view.Id));

        return picture;
    }

    public void Dispose()
    {
        _renderer.Dispose();
    }
}
