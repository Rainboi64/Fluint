//
// DetailsPanel.Living.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

// What has grown from a script, and one piece of it.
public sealed partial class DetailsPanel
{
    private (string Script, long Project, PropertyMap Settings) _settingsOf = ("", -1, PropertyMap.Empty);

    private void DrawLiving(IPanelUi ui, MapController map, string key, SceneObject thing)
    {
        if (!map.Document.Registry.TryGet<Grown>(thing.Entity, out var grown))
        {
            return;
        }

        var growth = map.Document.Growths.Of(thing.Id);
        ui.Text(Text("details.living", "Has grown from {0}", grown.Script), ThemeColor.Muted);
        ui.Text(growth.IsGrowing ? Text("details.growing", "Growing, {0}", growth.Progress.ToString("0%", CultureInfo.InvariantCulture))
            : Text("details.pieces", "{0} pieces", growth.Pieces.Length), ThemeColor.Muted);
        foreach (var problem in map.Document.ContentOf(thing.Entity)?.Problems ?? [])
        {
            ui.Text(problem, ThemeColor.Problem);
        }

        DrawGrownOn(ui, map, thing.Entity);
        var seed = grown.Seed;
        if (ui.Number($"seed.{key}", ref seed, label: Text("details.seed", "Seed"), hint: Text("details.seed.hint", "Decides everything that is left to chance. The same number grows the same thing."), step: 1))
        {
            Drag(ui, map, new { op = "set_growth", objects = Selection, seed });
        }

        if (ui.Button("new_seed", Text("details.new_seed", "New seed"), hint: Text("details.new_seed.hint", "Grows it differently. What was changed by hand stays.")))
        {
            Run(map, new { op = "set_growth", objects = Selection, new_seed = true });
        }

        var settings = SettingsOf(grown.Script);
        if (settings.Count > 0)
        {
            ui.Heading(Text("details.settings", "Settings"));
        }

        foreach (var (name, usual) in settings)
        {
            DrawSetting(ui, map, key, name, usual, grown.Settings[name]);
        }

        DrawChanges(ui, map, thing, growth);
    }

    // Nothing to choose here: it is what it was painted on, and the operation set_growth changes it.
    private void DrawGrownOn(IPanelUi ui, MapController map, Entity thing)
    {
        var document = map.Document;
        if (!document.Registry.TryGet<GrownOn>(thing, out var on))
        {
            return;
        }

        var names = on.Things.Select(id => document.Registry.TryGetEntity(id, out var below) ? document.NameOf(below) : null).OfType<string>().ToList();
        if (names.Count > 0)
        {
            ui.Text(Text("details.grown_on", "Grows on {0}", string.Join(", ", names)), ThemeColor.Muted);
        }

        if (document.Growths.GoneText(thing) is { } gone)
        {
            ui.Text(gone, ThemeColor.Problem);
        }
    }

    private void DrawSetting(IPanelUi ui, MapController map, string key, string name, string usual, string? own)
    {
        var (id, label) = ($"setting.{key}.{name}", Words(name));
        using var parsed = JsonDocument.Parse(usual);
        var kind = parsed.RootElement.ValueKind;
        var json = own ?? usual;
        switch (kind)
        {
            case JsonValueKind.Number when double.TryParse(json, CultureInfo.InvariantCulture, out var number):
                var value = (float)number;
                // A whole number as the default says nothing about whether half of it makes sense, so the arrows go by one but a person can type 0.5.
                if (ui.Number(id, ref value, label: label, step: usual.Contains('.') ? 0.01f : 0.1f))
                {
                    Set(Math.Round(value, 4), true);
                }

                break;
            case JsonValueKind.True or JsonValueKind.False:
                var isOn = json == "true";
                if (ui.Checkbox(id, ref isOn, label))
                {
                    Set(isOn, false);
                }

                break;
            case JsonValueKind.String:
                var text = json.StartsWith('"') ? JsonSerializer.Deserialize<string>(json)! : json;
                if (ui.TextField(id, ref text, label))
                {
                    Set(text, false);
                }

                break;
        }

        void Set(object value, bool isDragged)
        {
            var request = new { op = "set_growth", objects = Selection, settings = new Dictionary<string, object> { [name] = value } };
            if (isDragged)
            {
                Drag(ui, map, request);
            }
            else
            {
                Run(map, request);
            }
        }
    }

    // The piece that was clicked inside of it or with Alt, and those that are not what the script says.
    private void DrawChanges(IPanelUi ui, MapController map, SceneObject thing, Growth growth)
    {
        if (!DrawChosenPiece(ui, map))
        {
            ui.Text(Text("details.choose_piece", "Double click a piece to go inside and choose it. Alt and a click choose one without going inside."), ThemeColor.Muted);
        }

        if (map.Document.Growths.LostText(thing.Entity) is { } lost)
        {
            ui.Text(lost, ThemeColor.Problem);
            if (ui.Button("forget_lost", Text("details.forget_lost", "Forget these changes")))
            {
                Change(new { op = "bring_back_piece", @object = thing.Id.ToString(), pieces = growth.Lost.Select(name => name.Path) });
            }
        }

        var changes = map.Document.MembersOf(thing.Entity).Count;
        if (changes > 0 && ui.Button("bring_back_all", Text("details.bring_back_all", "Undo all changes by hand ({0})", changes), hint: Text("details.bring_back_all.hint", "All pieces grow as the script says again, also those that were removed.")))
        {
            Change(new { op = "bring_back_piece", @object = thing.Id.ToString() });
        }

        void Change(object request)
        {
            map.ExecuteJson(LevelJson.Serialize(request));
        }
    }

    // The piece that was clicked with Alt, which can also be on one that was changed before.
    private bool DrawChosenPiece(IPanelUi ui, MapController map)
    {
        if (map.ChosenPiece is not var (thing, name))
        {
            return false;
        }

        var id = thing.ToString();
        var along = map.Document.Growths.Of(thing).CountOn(name);
        ui.Heading(name.Path);
        if (along > 0)
        {
            ui.Text(along == 1 ? Text("details.goes_along.one", "1 piece grows on it and goes along with it.")
                : Text("details.goes_along", "{0} pieces grow on it and go along with it.", along), ThemeColor.Muted);
        }

        using (ui.Columns(2))
        {
            if (ui.Button("change_piece", Text("details.change_piece", "Change this piece"), hint: Text("details.change_piece.hint", "Makes it an object of its own in the tree of objects, which stays as you make it when the rest grows again.")))
            {
                if (map.ExecuteJson(LevelJson.Serialize(new { op = "change_piece", @object = id, pieces = new[] { name.Path } })) != null && map.Document.Growths.ChangeOf(thing, name) is { } changed)
                {
                    map.Session.Selection = LevelSelection.Of(map.Document.IdOf(changed));
                }
            }

            if (ui.Button("remove_piece", along == 0 ? Text("details.remove_piece", "Remove this piece") : Text("details.remove_pieces", "Remove {0} pieces", along + 1),
                    hint: along == 0 ? null : Text("details.remove_pieces.hint", "The piece and everything that grows on it. All of it can be brought back.")))
            {
                map.ExecuteJson(LevelJson.Serialize(new { op = "change_piece", @object = id, pieces = new[] { name.Path }, removed = true }));
                map.Piece = null;
            }
        }

        return true;
    }

    private void DrawPiece(IPanelUi ui, MapController map, string key, SceneObject item)
    {
        if (!map.Document.Registry.TryGet<ByHand>(item.Entity, out var by) || map.Document.GroupOf(item.Entity) is not { } thing)
        {
            return;
        }

        var (name, id) = (map.Document.NameOf(thing), map.Document.IdOf(thing).ToString());
        ui.Text(Text("details.piece", "The piece \"{0}\" of {1}, changed by hand", by.Piece.Path, name), ThemeColor.Muted);
        var state = map.Document.Growths.StateOf(item.Entity);
        var along = map.Document.Growths.Of(map.Document.IdOf(thing)).CountOn(by.Piece);
        if (state is ChangeState.Shown or ChangeState.Removed && along > 0)
        {
            ui.Text(along == 1 ? Text("details.goes_along.one", "1 piece grows on it and goes along with it.")
                : Text("details.goes_along", "{0} pieces grow on it and go along with it.", along), ThemeColor.Muted);
        }

        if (state == ChangeState.Lost)
        {
            ui.Text(Text("details.piece.lost", "It does not grow any more. The change is kept and comes back when the piece does."), ThemeColor.Problem);
        }
        else if (state == ChangeState.Removed)
        {
            ui.Text(Text("details.piece.removed", "It is removed."), ThemeColor.Muted);
        }
        else if (state == ChangeState.RemovedWithParent)
        {
            ui.Text(Text("details.piece.removed_with", "What it grows on is removed. It comes back together with that."), ThemeColor.Muted);
        }
        else if (item.Materials.Count > 0 && !map.Document.Registry.Has<PrefabLink>(item.Entity))
        {
            var material = item.Materials[0];
            if (ui.Choice($"piece_material.{key}", ref material, MaterialMenu.NamesIn(map), Text("details.material", "Material"), true, NoneOr(1)))
            {
                Run(map, new { op = "change_piece", @object = id, pieces = new[] { by.Piece.Path }, material = material.Trim() });
            }
        }

        if (ui.Button("bring_back", Text("details.bring_back", "Let it grow again"), hint: Text("details.bring_back.hint", "Takes back what was changed by hand.")))
        {
            Run(map, new { op = "bring_back_piece", @object = id, pieces = new[] { by.Piece.Path } });
        }

        DrawChosenPiece(ui, map);
    }

    // Asked for on every frame, and it reads a file.
    private PropertyMap SettingsOf(string script)
    {
        var revision = project?.Revision ?? 0;
        if (_settingsOf.Script != script || _settingsOf.Project != revision)
        {
            try
            {
                _settingsOf = (script, revision, calculator?.SettingsOf(script) ?? PropertyMap.Empty);
            }
            catch (LevelEditException)
            {
                _settingsOf = (script, revision, PropertyMap.Empty); // Said already by the object itself.
            }
        }

        return _settingsOf.Settings;
    }
}
