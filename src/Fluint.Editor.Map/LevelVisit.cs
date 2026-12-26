//
// LevelVisit.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Walking;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map;

/// <summary>The map editor without its panels and tools: one 3D view in which nothing of the level can be changed.</summary>
public sealed class LevelVisit : ILevelVisit
{
    private const string View = "1";

    private readonly VisitInput _input;
    private readonly MapController _map;
    private readonly Palette _palette;
    private readonly MapRenderer _renderer;

    public LevelVisit(ModulePacket packet, IGraphicsFactory factory, LevelWorkspace workspace, ILevelEditor editor, ILevelDocuments documents, ISolidTriangulator triangulator,
        IMaterialPalette materials, IPrefabs? prefabs = null, IMaterials? library = null, IMaterialImages? images = null, IMaterialScripts? scripts = null, ILevelLights? lights = null,
        IBindingsManager? bindings = null, ITheme? theme = null, ILocalizationManager? texts = null, ILevelKeys? keys = null, ILevelScripts? actors = null)
    {
        _map = new MapController(workspace, editor, documents, triangulator, () => [], new MapKeys(bindings), prefabs, texts, library, images, scripts) { KnownOperations = () => [] };
        var forms = packet.ViewInstances<IReadOnlyList<EntityForm>>(modules => [.. modules.OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms)]);
        _map.FormOf = name => forms.Value.FirstOrDefault(form => form.ClassName == name);
        var overlays = packet.ViewInstances<IReadOnlyList<IMapOverlay>>(modules => [.. modules.OfType<IMapOverlay>()]);
        _map.Overlays = () => overlays.Value;
        (_map.Followed.Keys, _map.Followed.Scripts) = (keys, actors);
        var looks = packet.ViewInstances<IReadOnlyList<ViewLookEntry>>(ViewLooks.Among);
        _map.Looks = new LookChoice(_map, () => looks.Value, null, texts) { OnlyShowsAll = true };
        _palette = new Palette(theme?.Current ?? new ThemeValues());
        _renderer = new MapRenderer(factory, materials, _palette, images, library, lights, scripts)
        {
            Looks = () => looks.Value,
            Failed = _map.Looks.Report,
            ScriptFailed = (script, exception) => _map.Say(texts.Text("look.script_failed", "The graphics card cannot draw {0}, so it stays as it was. {1}", script, exception.Message.Split('\n')[0]), true)
        };
        _input = new VisitInput(_map);
        _map.State.Views.Clear();
        _map.State.Views[View] = new MapViewInfo(LevelView.Perspective, ViewLooks.Materials);
        _map.State.ActiveView = View;
    }

    public (string Text, bool IsProblem, double Age) Message => _map.Message;

    public MapWalk? Walk
    {
        get => _map.State.Walks.TryGetValue(View, out var walk) ? walk : null;
        set
        {
            if (value is { } walk)
            {
                if (walk == MapWalk.OnFoot && Walk == null && _map.ViewOf(View) is { } view)
                {
                    Landing.Land(_map, view);
                }

                _map.State.Walks[View] = walk;
            }
            else
            {
                _map.State.Walks.Remove(View);
            }
        }
    }

    public string? Hint => _map.Followed.Hint ?? _map.Walk.Hint;

    public bool CanTake
    {
        get;
        private set;
    }

    public void ShowAll()
    {
        _map.Actions.Frame();
    }

    public TextureView Draw(VisitFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        _map.State.Views[View] = new MapViewInfo(LevelView.Perspective, frame.Look);
        _map.State.Panes.Clear();
        _map.State.Panes[View] = new MapPane(Vector2.Zero, frame.Size);
        _input.Follow(frame.Input, frame.IsTouch, frame.Fingers.IsTouchpadScroll);
        _map.Looks!.Follow();
        _map.Update(_input, frame.Time, frame.HasInput ? View : null, frame.HasInput, frame.Fingers);
        CanTake = frame.HasInput && !frame.IsTouch && _map.Document.Motion.Hand == null && _input.CanTake(frame.Input.MouseLocation);
        _renderer.Update(_map.Scene, _palette, [], [], default);
        return _renderer.Draw(_map.ViewOf(View)!, frame.Scale, 1, _map.Looks.ShownIn(View));
    }

    public void Dispose()
    {
        _map.Close();
        _renderer.Dispose();
    }
}
