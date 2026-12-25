//
// DetailsPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>What can be changed: the selection, or the block that was just built, or the next one.</summary>
/// <remarks>
///     A value that is dragged changes the level at once. The first change of a drag is a step of its own, and every further one
///     takes its place (<see cref="ILevelEditor.Amend" />), so the drag is one undo step.
/// </remarks>
/// <param name="packet">Has the modules with entity classes.</param>
/// <param name="texts">The translations.</param>
/// <param name="calculator">Knows the settings of what has grown. Null when no loaded module does.</param>
/// <param name="project">To read the settings again only when a file changed.</param>
/// <param name="palette">The colours of materials without an image.</param>
public sealed partial class DetailsPanel(ModulePacket packet, ILocalizationManager texts, IGrowthCalculator? calculator = null, IVirtualFileSystem? project = null,
    IMaterialPalette? palette = null) : MapPanel(packet, texts), IDisposable
{
    public const string PanelId = "map.details";

    // Nothing gets thinner than a millimetre.
    private const float Thinnest = 0.001f;

    private static readonly string[] Selection = ["@selection"];

    private readonly InstancedView<IReadOnlyList<string>> _classes = packet.ViewInstances<IReadOnlyList<string>>(modules =>
        [.. modules.OfType<IEntityCatalog>().SelectMany(catalog => catalog.Classes).Distinct(StringComparer.Ordinal)]);

    private readonly MaterialColors _colors = new(palette);
    private readonly Dictionary<string, PanelIcon> _icons = [];
    private readonly Thumbnails _pictures = new(null);

    // What modules know about components of their own.
    private readonly InstancedView<IReadOnlyList<IObjectDetails>> _more = packet.ViewInstances<IReadOnlyList<IObjectDetails>>(modules => [.. modules.OfType<IObjectDetails>()]);

    // And what they know about a whole level.
    private readonly InstancedView<IReadOnlyList<ILevelDetails>> _ofLevel = packet.ViewInstances<IReadOnlyList<ILevelDetails>>(modules => [.. modules.OfType<ILevelDetails>()]);

    // What other modules have that can be selected, such as the boxes of a script.
    private readonly InstancedView<IReadOnlyList<ISelectionDetails>> _others = packet.ViewInstances<IReadOnlyList<ISelectionDetails>>(modules => [.. modules.OfType<ISelectionDetails>()]);

    // What was there when a drag began, and the undo step it has made so far.
    private (object? Start, LevelUndoStep? Step) _drag;
    private IReadOnlyList<OperationInfo>? _iconsOf;

    public override string Id => PanelId;

    public override string Title => Text("details.title", "Details");

    public void Dispose()
    {
        _pictures.Dispose();
    }

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        var map = window.Controller;
        if (CommandContext.Current == null)
        {
            _pictures.Begin(window.Graphics);
        }

        if (map.Desk.Source != SelectionDesk.Level && _others.Value.FirstOrDefault(one => one.Source == map.Desk.Source) is { HasSomething: true } other)
        {
            other.Draw(ui);
            return;
        }

        // While something is dragged in a view, or follows the mouse, the level belongs to that.
        using (ui.Disabled(map.IsDragging && !map.IsToolWaiting))
        {
            if (map.Inside.IsOn)
            {
                ui.Text(Text("inside.details", "Inside of {0}. {1} goes one step out.", string.Join(" > ", map.Inside.Path.Select(group => group.Name)),
                    map.Keys.NameOf(MapKeys.SelectNothing)), ThemeColor.Muted);
            }

            if (map.Edit.Block is { } block)
            {
                DrawElements(ui, map, block);
            }
            else if (map.ActiveTool is IShapeBuilder builder)
            {
                DrawShape(ui, map, builder);
            }
            else if (map.ActiveTool is IToolSettings settings)
            {
                DrawTool(ui, map, settings);
            }
            else if (map.Actions.HasSelection)
            {
                DrawSelection(ui, map);
            }
            else
            {
                DrawLevel(ui, map);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The next block, and the one that was just built
    // ---------------------------------------------------------------------------------------------------------

    private void DrawShape(IPanelUi ui, MapController map, IShapeBuilder builder)
    {
        var state = map.State;
        var shapes = Shapes.Of(map.Operations);
        ui.Heading(builder.Adjusted(map) ?? Text("details.new", "New block"), true);
        var chosen = state.Shape;
        var isChanged = ui.Pictures("shape", ref chosen, [.. shapes.Select(one => new PanelPicture(one.Name, TitleOf(one), IconOf(map, one), one.Description))],
            Text("details.shape", "Shape"));
        state.Shape = chosen;
        var others = Shapes.NotDrawable(map.Operations);
        if (others.Count > 0)
        {
            ui.Text(Text("details.not_drawable", "Not drawn with the mouse, because a box does not describe them: {0}. Commands can build them.",
                string.Join(", ", others.Select(other => TitleOf(other).ToLowerInvariant()))), ThemeColor.Muted);
        }

        if (shapes.FirstOrDefault(one => one.Name == state.Shape) is not { } shape)
        {
            return;
        }

        // Grabbed with a key, it is somewhere else than where it was built.
        var current = map.Transform.IsRunning ? map.SelectionBounds : builder.BoxOf(map);
        var options = Shapes.OptionsOf(shape).Where(option => option.Type is "integer" or "number" or "boolean" or "text" or "choice" or "choice[]").ToList();
        if (options.Count > 0)
        {
            ui.Heading(TitleOf(shape));
            foreach (var option in options)
            {
                isChanged |= DrawOption(ui, map, shape, option, current ?? state.LastBlock);
            }
        }

        if (builder.CountsOf(map) is { } counts)
        {
            DrawCounts(ui, map, builder, counts);
        }

        var material = state.Material;
        if (ui.Choice("material", ref material, MaterialMenu.NamesIn(map), Text("details.material", "Material"), true, Text("details.none", "None")))
        {
            state.Material = material.Trim();
            isChanged = true;
        }

        if (current is not { } box)
        {
            ui.Text(Text("details.draw", "Drag a rectangle, or click the corners of any other shape. Scrolling bends the line that is being drawn. On a block the shape is then pulled up, or down into the block, which cuts a hole: scroll, or type a number, with a minus for down. In a flat view beside all blocks it is as deep as the last one, until you scroll or type."), ThemeColor.Muted);
            return;
        }

        var (min, size) = (box.Min, box.Size);
        if (ui.Vector("position", ref min, Text("details.position", "Position"), unit: "m"))
        {
            (box, isChanged) = (new LevelBounds(min, min + size), true);
        }

        if (ui.Vector("size", ref size, Text("details.size", "Size"), Thinnest, unit: "m"))
        {
            (box, isChanged) = (new LevelBounds(min, min + size), true);
        }

        if (isChanged)
        {
            builder.Change(map, box);
        }

        if (state.PendingBlock == null)
        {
            return;
        }

        if (builder.ProblemOf(map) is { } problem)
        {
            ui.Text(problem, ThemeColor.Problem);
        }

        if (ui.Button("discard", Text("details.discard", "Discard"), hint: map.Keys.NameOf(MapKeys.Cancel)))
        {
            map.ActiveTool?.Cancel(map);
        }
    }

    private void DrawCounts(IPanelUi ui, MapController map, IShapeBuilder builder, BlockCounts counts)
    {
        if (counts.Corners is { } corners && ui.Number("corners", ref corners, 1, EvenOutline.Most, Text("details.corners", "Corners"),
                Text("details.corners.hint", "3 is a triangle, 6 a hexagon. 1 is round, 2 a lens. {0} while drawing: scroll to change it.", map.Keys.NameOf(MapKeys.Counts)), 1))
        {
            counts = counts with { Corners = corners };
            builder.Change(map, counts);
        }

        ui.Text(Text("details.parts", "Parts"), ThemeColor.Muted);
        int[] parts = [counts.PartsX, counts.PartsY, counts.PartsZ];
        var isDivided = false;
        for (var axis = 0; axis < 3; axis++)
        {
            isDivided |= ui.Number($"parts_{"xyz"[axis]}", ref parts[axis], 1, BlockCounts.MostParts, $"{"XYZ"[axis]}",
                Text("details.parts.hint", "Into how many parts the surface is divided along {0}. Each line has corners to move in Edit mode.", "XYZ"[axis]), 1);
        }

        if (isDivided)
        {
            builder.Change(map, counts with { PartsX = parts[0], PartsY = parts[1], PartsZ = parts[2] });
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A tool that can be set up
    // ---------------------------------------------------------------------------------------------------------

    private void DrawTool(IPanelUi ui, MapController map, IToolSettings tool)
    {
        var name = map.ActiveTool!.Id;
        ui.Heading(Text($"tool.{name}", map.ActiveTool.Title), true);
        foreach (var (info, value) in tool.SettingsOf(map))
        {
            var id = $"tool.{name}.{info.Name}";
            if (DrawValue(ui, id, id, info, value) is { } to && tool.Set(map, info.Name, JsonSerializer.Serialize(to)) is { } problem)
            {
                map.Say(problem, true);
            }
        }

        if (tool.ProblemOf(map) is { } reason)
        {
            ui.Text(reason, ThemeColor.Problem);
        }
    }

    // The shape itself, built small and seen from above a corner. So a shape from any module has an icon.
    private PanelIcon IconOf(MapController map, OperationInfo shape)
    {
        // A module was added or replaced: its shape may look different now.
        if (!ReferenceEquals(_iconsOf, map.Operations))
        {
            if (_iconsOf == null || !_iconsOf.SequenceEqual(map.Operations))
            {
                _icons.Clear();
            }

            _iconsOf = map.Operations;
        }

        if (_icons.TryGetValue(shape.Name, out var icon))
        {
            return icon;
        }

        var box = new LevelBounds(Vector3.Zero, new Vector3(3, 2.4f, 3));
        var plain = new MapState();
        // Thirteen steps are a grey patch at this size.
        plain.ShapeOptions[shape.Name] = shape.Parameters.Where(option => option is { Type: "integer", Required: true })
            .Aggregate(PropertyMap.Empty, (options, option) => options.WithNumber(option.Name, 5));
        var lines = ShapePreview.Of(map.Documents, map.Editor, Shapes.Request(plain, shape, box)).Lines
            .Select(line => new[] { ObjectDrawing.Flat(line.From), ObjectDrawing.Flat(line.To) }).ToList();
        if (lines.Count > 0)
        {
            var (min, max) = (lines.SelectMany(line => line).Aggregate(Vector2.Min), lines.SelectMany(line => line).Aggregate(Vector2.Max));
            var scale = 1 / Math.Max(max.X - min.X, max.Y - min.Y);
            var offset = (Vector2.One - (max - min) * scale) * 0.5f;
            lines = [.. lines.Select(line => line.Select(point => (point - min) * scale + offset).ToArray())];
        }

        return _icons[shape.Name] = new PanelIcon(shape.Name, lines) { LineWidth = 1.2f };

    }

    private bool DrawOption(IPanelUi ui, MapController map, OperationInfo shape, OperationParameter option, LevelBounds box)
    {
        var json = Shapes.ValueOf(map.State, shape, option, box);
        var id = $"{shape.Name}.{option.Name}";
        var label = Text($"option.{option.Name}", Words(option.Name));
        var chosen = map.State.ShapeOptions.GetValueOrDefault(shape.Name, PropertyMap.Empty);
        PropertyMap? next = null;
        switch (option.Type)
        {
            case "boolean":
                var isOn = json == "true";
                if (ui.Checkbox(id, ref isOn, label, option.Description))
                {
                    next = chosen.With(option.Name, isOn ? "true" : "false");
                }

                break;
            case "choice":
                var word = json?.Trim('"') ?? "";
                if (ui.Choice(id, ref word, option.Choices ?? [], label, hint: option.Description))
                {
                    next = chosen.WithText(option.Name, word);
                }

                break;
            case "choice[]":
                ui.Heading(label);
                var active = json == null ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? [];
                using (ui.Columns(2))
                {
                    foreach (var one in option.Choices ?? [])
                    {
                        var isChosen = active.Contains(one);
                        if (ui.Checkbox($"{id}.{one}", ref isChosen, Text($"option.{option.Name}.{one}", Words(one)), option.Description))
                        {
                            next = chosen.With(option.Name, JsonSerializer.Serialize(isChosen ? active.Append(one) : active.Where(other => other != one)));
                        }
                    }
                }

                break;
            case "text":
                var text = json == null ? "" : JsonSerializer.Deserialize<string>(json) ?? "";
                if (ui.TextField(id, ref text, label, Text("details.none", "None"), hint: option.Description))
                {
                    next = text.Length == 0 ? chosen.Without(option.Name) : chosen.WithText(option.Name, text);
                }

                break;
            case "integer":
                var count = int.TryParse(json, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole) ? whole : 0;
                if (ui.Number(id, ref count, label: label, hint: option.Description, step: 1))
                {
                    next = chosen.WithNumber(option.Name, count);
                }

                break;
            default:
                var number = float.TryParse(json, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
                if (ui.Number(id, ref number, label: label, hint: option.Description, step: 0.01f))
                {
                    next = chosen.WithNumber(option.Name, Math.Round(number, 4));
                }

                break;
        }

        if (next == null)
        {
            return false;
        }

        map.State.ShapeOptions[shape.Name] = next;
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The selection
    // ---------------------------------------------------------------------------------------------------------

    private void DrawSelection(IPanelUi ui, MapController map)
    {
        var objects = map.Session.Selection.Objects.Select(map.Scene.Find).OfType<SceneObject>().ToList();
        var single = objects.Count == 1 ? objects[0] : null;
        // Every field belongs to this selection, so that half a word typed for one object cannot end up in the next.
        var key = single?.Id.ToString() ?? $"{objects[0].Id}+{objects.Count - 1}";
        ui.Heading(single?.Name ?? Text("details.several", "{0} objects", objects.Count), true, single == null ? null : map.Scene.Find(single.Group)?.Name);
        // Asked for first, because it brings the scene up to date in the middle of a drag.
        var things = map.SelectionBounds == null ? null : ThingsOf(map);
        if (single is { Kind: LevelObjectKind.Surface })
        {
            ui.Text(Text("details.surface", "A surface. It is where its grid is, and as high as its value says. The tool Sculpt changes it."), ThemeColor.Muted);
        }
        else if (things != null)
        {
            DrawPlace(ui, map, key, things);
        }

        if (single != null)
        {
            var name = single.Name;
            if (ui.TextField($"name.{key}", ref name, Text("details.name", "Name")))
            {
                Run(map, new { op = "arrange", objects = Selection, name = name.Trim() });
            }
        }

        if (single is { Kind: LevelObjectKind.Group })
        {
            ui.Text(Text("details.group.inside", "A group. A double click on something in it goes inside and selects only that."), ThemeColor.Muted);
        }
        else if (single is { Kind: LevelObjectKind.Copy })
        {
            DrawCopy(ui, map, single);
        }
        else if (single is { Kind: LevelObjectKind.Living })
        {
            DrawLiving(ui, map, key, single);
        }
        else if (single is { Kind: LevelObjectKind.Piece })
        {
            DrawPiece(ui, map, key, single);
        }

        foreach (var details in single == null ? [] : _more.Value.Where(details => details.Knows(map.Document, single.Entity)))
        {
            details.Draw(ui, map, single.Entity);
        }

        // What is in a copy belongs to its prefab, and what has grown to its script.
        var solids = (things?.Objects ?? []).Where(item => item.Kind is not (LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Piece or LevelObjectKind.Repeat) && item.Class == null && item.HasGeometry).ToList();
        if (solids.Count > 0)
        {
            DrawMaterial(ui, map, key, solids.SelectMany(item => item.Materials).Distinct().Take(2).ToList());
        }

        DrawLayer(ui, map, key, objects);
        if (single is { Kind: LevelObjectKind.Entity or LevelObjectKind.Solid })
        {
            DrawEntity(ui, map, key, single);
        }

        DrawActions(ui, map, objects);
    }

    private void DrawCopy(IPanelUi ui, MapController map, SceneObject copy)
    {
        ui.Text(Text("details.copy", "A copy of {0}", map.Actions.PrefabOf(copy.Id) ?? ""), ThemeColor.Muted);
        foreach (var problem in map.Document.ContentOf(copy.Entity)?.Problems ?? [])
        {
            ui.Text(problem, ThemeColor.Problem);
        }
    }

    private void DrawMaterial(IPanelUi ui, MapController map, string key, List<string> used)
    {
        var material = used.Count == 1 ? used[0] : "";
        var picture = material.Length > 0 ? map.Images?.Find(material) : null;
        ui.Heading(Text("details.material", "Material"));
        using (ui.Columns(0.16f, 1))
        {
            ui.Canvas($"swatch.{key}", 28, canvas =>
            {
                var side = Math.Min(canvas.Size.X, canvas.Size.Y);
                if (picture?.Pixels is { } pixels && _pictures.Of(pixels) is { } view)
                {
                    canvas.Image(view, Vector2.Zero, new Vector2(side, side));
                }
                else
                {
                    canvas.Fill(Vector2.Zero, new Vector2(side, side), used.Count == 1 && _colors.Of(map, material) is { } color ? CanvasColor.FromData(color) : ThemeColor.Field, 1, 3);
                }
            }, picture?.Name);
            if (ui.Choice($"material.{key}", ref material, MaterialMenu.NamesIn(map), "", true, NoneOr(used.Count)))
            {
                map.Actions.SetMaterial(material);
            }
        }

        if (picture != null)
        {
            ui.Text(picture.Problem ?? Text("details.image", "{0}, every {1}", picture.Name, Snapping.Metres(picture.Width)), picture.Problem != null ? ThemeColor.Problem : ThemeColor.Muted);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Edit mode
    // ---------------------------------------------------------------------------------------------------------

    private void DrawElements(IPanelUi ui, MapController map, SceneObject block)
    {
        var edit = map.Edit;
        ui.Heading(Text("edit.title", "Edit mode: {0}", block.Name), true);
        var kind = edit.Kind.ToString();
        if (ui.Pictures("edit.kind", ref kind, [.. Enum.GetValues<ElementKind>().Select(one => new PanelPicture(one.ToString(), Texts.NameOf(one), Icons.Of(one)))]))
        {
            edit.Choose(Enum.Parse<ElementKind>(kind));
        }

        var picked = map.Session.Selection.Picked.ToList();
        ui.Text(picked.Count == 0 ? Text("edit.none", "Nothing is picked.")
            : Text("edit.picked", "{0} picked", Texts.Count(edit.Kind, picked.Count)), picked.Count == 0 ? ThemeColor.Muted : ThemeColor.Text);
        if (map.SelectionBounds is { } box)
        {
            // The field belongs to what is picked, so that half a number typed for one corner cannot end up in the next.
            var position = box.Min;
            if (ui.Vector($"edit.position.{block.Id}.{picked[0]}+{picked.Count - 1}", ref position, Text("details.position", "Position"), unit: "m",
                    hint: box.Size.Length() > 0 ? Text("details.position.hint", "The lowest x, y and z of the box around it.") : null))
            {
                var from = Begin(ui, box);
                Drag(ui, map, SelectionRequests.Move(map, position - from.Min));
            }

            if (box.Size.Length() > 0)
            {
                ui.Text(Text("edit.size", "{0} in size", Snapping.Metres(box.Size)), ThemeColor.Muted);
            }
        }

        DrawHole(ui, map);
        DrawFaces(ui, map, block);
        DrawRounding(ui, map);
        using (ui.Columns(2))
        {
            if (ui.Button("edit.all", Text("edit.all", "Pick all"), hint: map.Keys.NameOf(MapKeys.SelectAll)))
            {
                edit.PickAll();
            }

            if (ui.Button("edit.leave", Text("edit.leave", "Leave Edit mode"), hint: map.Keys.NameOf(MapKeys.EditMode)))
            {
                edit.Leave();
            }
        }
    }

    // Everything is calculated from where the drag began, because that is what the step before is taken back to.
    private T Begin<T>(IPanelUi ui, T now) where T : notnull
    {
        if (ui.IsContinuing && _drag.Start is T start)
        {
            return start;
        }

        _drag = (now, null);
        return now;
    }

    private void Drag(IPanelUi ui, MapController map, object request)
    {
        var steps = map.Session.History.Undo;
        var json = SelectionRequests.AsJson(request);
        var isMore = ui.IsContinuing && _drag.Step != null && ReferenceEquals(steps.LastOrDefault(), _drag.Step);
        var before = isMore ? steps.ElementAtOrDefault(steps.Count - 2) : steps.LastOrDefault();
        if ((isMore ? map.Run(() => map.Editor.Amend(map.Session, json)) : map.ExecuteJson(json)) != null)
        {
            // Dragged back to where it began there is no step any more, and the newest one is about something else.
            _drag.Step = steps.LastOrDefault() is { } step && !ReferenceEquals(step, before) ? step : null;
        }
    }

    private void DrawLayer(IPanelUi ui, MapController map, string key, List<SceneObject> objects)
    {
        if (objects.Any(item => item.Kind == LevelObjectKind.Layer))
        {
            return;
        }

        var layers = map.Scene.Objects.Where(item => item.Kind == LevelObjectKind.Layer).Select(item => item.Name).ToList();
        var used = objects.Select(item => map.Scene.Find(item.Layer)?.Name ?? "").Distinct().ToList();
        var layer = used.Count == 1 ? used[0] : "";
        if (!ui.Choice($"layer.{key}", ref layer, [.. layers.Prepend("")], Text("details.layer", "Layer"), true, NoneOr(used.Count)))
        {
            return;
        }

        layer = layer.Trim();
        var steps = new List<object>();
        if (layer.Length > 0 && !layers.Contains(layer))
        {
            steps.Add(new { op = "create_layer", name = layer });
        }

        steps.Add(new { op = "arrange", objects = Selection, layer });
        Run(map, steps);
    }

    private void DrawEntity(IPanelUi ui, MapController map, string key, SceneObject item)
    {
        var name = item.Class ?? "";
        if (ui.Choice($"class.{key}", ref name, Classes(map), Text("details.class", "Entity class"), true, Text("details.none", "None")) && name.Trim().Length > 0)
        {
            Run(map, new { op = "set_entity", objects = Selection, @class = name.Trim() });
        }

        if (item.Class == null || !map.Document.Registry.TryGet<EntityClass>(item.Entity, out var entity))
        {
            return;
        }

        ui.Heading(Text("details.properties", "Properties"));
        var known = DrawForm(ui, map, key, item, entity);
        using (ui.Columns(1, 0.14f))
        {
            foreach (var (property, json) in entity.Properties.Where(own => !known.Contains(own.Key)).ToList())
            {
                var text = json.StartsWith('"') ? JsonSerializer.Deserialize<string>(json)! : json;
                if (ui.TextField($"property.{key}.{property}", ref text, property))
                {
                    Set(map, property, text);
                }

                if (ui.Button($"remove.{key}.{property}", Text("details.remove", "Remove {0}", property), icon: Icons.Remove))
                {
                    Run(map, new { op = "set_entity", objects = Selection, unset = new[] { property } });
                }
            }
        }

        var added = "";
        if (!ui.TextField($"add.{key}", ref added, "", Text("details.add", "Add: name = value")))
        {
            return;
        }

        if (added.Split('=', 2) is [var left, var right] && left.Trim().Length > 0)
        {
            Set(map, left.Trim(), right.Trim());
        }
        else
        {
            map.Say(Text("details.add.problem", "Write a property as name = value."), true);
        }
    }

    private static void Set(MapController map, string key, string text)
    {
        // 5, true and [1, 2, 3] are stored as what they are; everything else is text.
        object value = text;
        try
        {
            value = JsonDocument.Parse(text).RootElement;
        }
        catch (JsonException)
        {
        }

        Run(map, new { op = "set_entity", objects = Selection, set = new Dictionary<string, object> { [key] = value } });
    }

    private void DrawActions(IPanelUi ui, MapController map, List<SceneObject> objects)
    {
        var actions = map.Actions;
        DrawRounding(ui, map);
        using (ui.Columns(2))
        {
            if (ui.Button("duplicate", Text("details.duplicate", "Duplicate"), hint: map.Keys.NameOf(MapKeys.Duplicate)))
            {
                actions.Duplicate();
            }

            if (ui.Button("turn", Text("details.turn", "Turn 90°"), hint: Text("details.turn.hint", "Around the upright axis")))
            {
                Run(map, new { op = "rotate", objects = Selection, axis = "y", degrees = 90, pivot = map.SelectionBounds?.Center ?? default });
            }

            if (objects.Any(item => item.Kind is LevelObjectKind.Group or LevelObjectKind.Repeat))
            {
                if (ui.Button("ungroup", Text("details.ungroup", "Ungroup"), hint: map.Keys.NameOf(MapKeys.Ungroup)))
                {
                    actions.Ungroup();
                }
            }
            else
            {
                using (ui.Disabled(objects.Count < 2))
                {
                    if (ui.Button("group", Text("details.group", "Group"), hint: Text("details.group.hint", "{0}, with two objects or more", map.Keys.NameOf(MapKeys.Group))))
                    {
                        actions.Group();
                    }
                }
            }

            if (actions.CanCombine)
            {
                foreach (var how in Enum.GetValues<SolidCombining>())
                {
                    if (ui.Button($"combine.{how}", actions.TitleOf(how), hint: actions.WhatIs(how)))
                    {
                        actions.Combine(how);
                    }
                }
            }

            if (actions.SelectedPrefab != null && ui.Button("open_prefab", Text("details.open_prefab", "Open prefab"),
                    hint: Text("details.open_prefab.hint", "To change all copies of it. A double click on a copy does the same.")))
            {
                actions.OpenPrefab();
            }

            if (actions.CanDetach && ui.Button("detach_copy", Text("details.detach_copy", "Detach copy"),
                    hint: Text("details.detach_copy.hint", "Turns it into normal objects, which no longer change with the prefab.")))
            {
                actions.DetachCopy();
            }

            if (actions.CanMakePlain && ui.Button("make_plain", Text("details.make_plain", "Make plain blocks"),
                    hint: Text("details.make_plain.hint", "Turns it into normal objects, which can be edited one by one and follow nothing any more.")))
            {
                actions.MakePlain();
            }

            if (ui.Button("delete", Text("details.delete", "Delete"), hint: map.Keys.NameOf(MapKeys.Delete)))
            {
                actions.Delete();
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Nothing selected
    // ---------------------------------------------------------------------------------------------------------

    private void DrawLevel(IPanelUi ui, MapController map)
    {
        ui.Heading(MapFiles.NameOf(map.Document), true);
        var visible = map.Scene.Objects.Count(item => item.HasGeometry);
        ui.Text(visible switch
        {
            0 when map.Document.IsPrefab => Text("details.empty_prefab", "An empty prefab."),
            0 => Text("details.empty", "An empty level."),
            1 => Text("details.one", "1 object"),
            _ => Text("details.several", "{0} objects", visible)
        }, ThemeColor.Muted);
        if (map.Document.IsPrefab)
        {
            ui.Text(Text("details.prefab", "This is a prefab. Its copies change when it is saved. The ring in the views is the zero point, where a copy is placed."),
                ThemeColor.Muted);
        }

        if (map.Scene.VisibleBounds() is { } box)
        {
            ui.Heading(map.Document.IsPrefab ? Text("details.prefab_size", "Size of the prefab") : Text("details.level_size", "Size of the level"));
            ui.Text(Snapping.Metres(box.Size));
        }

        foreach (var details in _ofLevel.Value)
        {
            if (details.Knows(map.Document))
            {
                details.Draw(ui, map);
            }
        }

        var keys = map.Keys;
        var fly = string.Concat(((string[])[MapKeys.FlyForward, MapKeys.FlyLeft, MapKeys.FlyBack, MapKeys.FlyRight]).Select(keys.NameOf));
        ui.Heading(Text("help.title", "Getting around"));
        Rows(
            (Text("help.draw", "Draw a block"), Text("help.draw.how", "{0}, then drag", keys.NameOf(MapKeys.ToolAction(BlockTool.ToolId)))),
            (Text("help.brush", "Paint with a script"), Text("help.draw.how", "{0}, then drag", keys.NameOf(MapKeys.ToolAction(BrushTool.ToolId)))),
            (Text("help.select", "Select"), Text("help.select.how", "{0}, then click", keys.NameOf(MapKeys.ToolAction(SelectTool.ToolId)))),
            (Text("help.inside", "Go inside of a group"), Text("help.inside.how", "double click")),
            (Text("help.outside", "Go out again"), keys.NameOf(MapKeys.SelectNothing)),
            (Text("help.zoom", "Zoom"), Text("help.zoom.how", "wheel")),
            (Text("help.pan", "Move the view"), Text("help.pan.how", "right drag")),
            (Text("help.fly", "Look and fly in 3D"), Text("help.fly.how", "right + {0}", fly)),
            (Text("help.orbit", "Circle in 3D"), Text("help.orbit.how", "middle drag")),
            (Text("help.frame", "Show selection"), keys.NameOf(MapKeys.Frame)),
            (Text("help.one_view", "One view, all views"), keys.NameOf(MapKeys.Maximise)),
            (Text("help.look", "Next look of the view"), keys.NameOf(MapKeys.NextLook)),
            (Text("help.section", "Cut the view open"), keys.NameOf(MapKeys.Section)),
            (Text("help.grid", "Grid size"), $"{keys.NameOf(MapKeys.GridSmaller)}  {keys.NameOf(MapKeys.GridLarger)}"));
        if (CommandKey.IsMac)
        {
            ui.Heading(Text("help.touchpad", "On the touchpad"));
            Rows(
                (Text("help.orbit", "Circle in 3D"), Text("help.touchpad.orbit", "two fingers")),
                (Text("help.pan", "Move the view"), Text("help.touchpad.pan", "Shift + two fingers")),
                (Text("help.zoom", "Zoom"), Text("help.touchpad.zoom", "pinch")),
                (Text("help.turn", "Turn the 3D view"), Text("help.touchpad.turn", "twist")),
                (Text("help.frame", "Show selection"), Text("help.touchpad.frame", "tap twice with two")));
        }

        return;

        void Rows(params ReadOnlySpan<(string What, string How)> rows)
        {
            using (ui.Columns(1.15f, 1))
            {
                foreach (var (what, how) in rows)
                {
                    ui.Text(what, ThemeColor.Muted);
                    ui.Text(how);
                }
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Pieces
    // ---------------------------------------------------------------------------------------------------------

    private string TitleOf(OperationInfo shape)
    {
        return Text($"shape.{shape.Name}", Shapes.TitleOf(shape.Name));
    }

    private string NoneOr(int used)
    {
        return used == 1 ? Text("details.none", "None") : Text("details.mixed", "Several");
    }

    private static string Words(string name)
    {
        var words = name.Replace('_', ' ');
        return words.Length == 0 ? name : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private static void Run(MapController map, object request)
    {
        map.ExecuteJson(LevelJson.Serialize(request));
    }

    private List<string> Classes(MapController map)
    {
        return map.Scene.Objects.Select(item => item.Class).OfType<string>().Concat(_classes.Value)
            .Distinct().Order(StringComparer.Ordinal).ToList();
    }
}
