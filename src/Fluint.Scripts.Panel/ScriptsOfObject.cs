//
// ScriptsOfObject.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Panel;

/// <summary>The scripts of the selected object and their settings, in the panel "Details". On a copy of a prefab also the settings of the scripts in it.</summary>
public sealed class ScriptsOfObject(LevelWorkspace workspace, IScriptEditor editor, ILevelScripts? scripts = null, IVirtualFileSystem? project = null, IPanelLayout? layout = null, ILocalizationManager? texts = null)
    : IObjectDetails
{
    private (long Revision, IReadOnlyList<string> Paths) _files = (-1, []);
    private LevelUndoStep? _step;

    public bool Knows(LevelDocument document, Entity entity)
    {
        return scripts != null && document.KindOf(entity) is LevelObjectKind.Solid or LevelObjectKind.Entity or LevelObjectKind.Copy or LevelObjectKind.Group or LevelObjectKind.Repeat or LevelObjectKind.Living or LevelObjectKind.Surface
                               && (document.Registry.Has<ObjectScripts>(entity) || document.Registry.Has<PrefabLink>(entity) || Files().Count > 0);
    }

    public void Draw(IPanelUi ui, IMapContext context, Entity entity)
    {
        var (document, id) = (context.Document, context.Document.IdOf(entity).ToString());
        document.Registry.TryGet<ObjectScripts>(entity, out var own);
        var settings = scripts!.SettingsOf(document, entity);
        for (var i = 0; i < own.Items.Length; i++)
        {
            var path = own.Items[i].Path;
            var number = own.Items.Take(i + 1).Count(script => script.Path == path);
            using (ui.Line())
            {
                if (!Files().Contains(path))
                {
                    ui.Text(ScriptFiles.NameOf(path), ThemeColor.Problem);
                }
                else if (ui.Button($"script.open.{id}.{i}", ScriptFiles.NameOf(path), hint: texts.Text("object.open.hint", "Shows how it is drawn, in the panel Script.")))
                {
                    Open(context, path);
                    return;
                }

                if (ui.Button($"script.remove.{id}.{i}", texts.Text("object.remove", "Remove"), hint: texts.Text("object.remove.hint", "Takes the script away from this object. The file stays.")))
                {
                    context.ExecuteJson(LevelJson.Serialize(new { op = "remove_script", objects = new[] { id }, script = path, number }));
                    return;
                }
            }

            foreach (var setting in settings.Where(setting => setting.Object.Length == 0 && setting.Number == i))
            {
                Show(ui, context, $"script.{id}.{i}.{setting.Variable.Name}", setting, (set, unset) => new { op = "set_script", objects = new[] { id }, script = path, number, set, unset });
            }
        }

        // The same setting of many things in a prefab is one line, because one name sets them all.
        var inside = settings.Where(setting => setting.Object.Length > 0).DistinctBy(setting => (setting.Variable.Name, setting.Variable.Type)).ToList();
        if (inside.Count > 0)
        {
            ui.Text(texts.Text("object.inside", "Scripts in this copy"), ThemeColor.Muted);
            foreach (var setting in inside)
            {
                Show(ui, context, $"script.copy.{id}.{setting.Variable.Name}", setting, (set, unset) => new { op = "set_copy_settings", objects = new[] { id }, set, unset });
            }
        }

        var chosen = "";
        if (Files().Count > 0 && ui.Choice($"script.add.{id}", ref chosen, [.. Files().Select(ScriptFiles.NameOf)], texts.Text("object.add", "Add a script")) && chosen.Length > 0)
        {
            context.ExecuteJson(LevelJson.Serialize(new { op = "add_script", objects = new[] { id }, script = chosen }));
        }
    }

    private void Open(IMapContext context, string path)
    {
        try
        {
            Opening.Open(workspace, editor, layout, path, "", Board.By);
        }
        catch (LevelEditException exception)
        {
            context.Say($"{exception.Message} {exception.Hint}".TrimEnd(), true);
        }
    }

    private void Show(IPanelUi ui, IMapContext context, string id, ActorSetting setting, Func<PropertyMap, string[], object> request)
    {
        var name = setting.Variable.Name;
        if (ScriptSettings.Describe(setting.Variable) is not { } info)
        {
            return; // A place or a list has no control. An agent can set it.
        }

        var json = setting.Value;
        if (ui.Value(id, info, ref json))
        {
            Change(ui, context, LevelJson.Serialize(json == null ? request(PropertyMap.Empty, [name]) : request(PropertyMap.Empty.With(name, json), [])));
        }
    }

    // One drag of the mouse is one undo step.
    private void Change(IPanelUi ui, IMapContext context, string request)
    {
        var steps = context.Session.History.Undo;
        var isMore = ui.IsContinuing && _step != null && ReferenceEquals(steps.LastOrDefault(), _step);
        var before = isMore ? steps.ElementAtOrDefault(steps.Count - 2) : steps.LastOrDefault();
        if (!isMore)
        {
            context.ExecuteJson(request);
        }
        else if (context.Editor.Amend(context.Session, request) is { Ok: false, Error: { } error })
        {
            context.Say(error.Message, true);
        }

        _step = context.Session.History.Undo.LastOrDefault() is { } step && !ReferenceEquals(step, before) ? step : null;
    }

    // Asked for on every picture, and it looks into folders.
    private IReadOnlyList<string> Files()
    {
        if (project != null && _files.Revision != project.Revision)
        {
            _files = (project.Revision, [.. ScriptFiles.In(project).Select(file => file.Path).Order(StringComparer.OrdinalIgnoreCase)]);
        }

        return _files.Paths;
    }
}
