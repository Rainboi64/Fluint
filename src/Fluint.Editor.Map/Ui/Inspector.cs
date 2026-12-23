//
// Inspector.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>The panel on the right. It shows what can be changed: the selection, or the block that was just built, or the next one.</summary>
internal sealed class Inspector(MapController map, Theme theme)
{
    private static readonly string[] Selection = ["@selection"];

    private readonly Dictionary<string, IReadOnlyList<(Vector2, Vector2)>> _icons = [];
    private IReadOnlyList<OperationInfo>? _iconsOf;
    private readonly Fields _fields = new(theme);
    private string _newProperty = "";

    private Fields Fields => _fields;

    private Theme Theme => theme;

    private Palette Palette => theme.Palette;

    public void Draw()
    {
        if (map.ActiveTool is BlockTool tool)
        {
            DrawBlock(tool);
        }
        else if (map.Actions.HasSelection)
        {
            DrawSelection();
        }
        else
        {
            DrawLevel();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The next block, and the one that was just built
    // ---------------------------------------------------------------------------------------------------------

    private void DrawBlock(BlockTool tool)
    {
        var state = map.State;
        var shapes = Shapes.Of(map.Operations);
        var current = tool.BoxOf(map);
        var before = (state.Shape, state.Material, state.ShapeOptions.GetValueOrDefault(state.Shape));
        Title(tool.Adjusted(map) ?? "New block");
        Theme.Heading("Shape");
        DrawPicker(shapes);
        if (shapes.FirstOrDefault(shape => shape.Name == state.Shape) is not { } shape)
        {
            return;
        }

        var box = current ?? state.LastBlock;
        var options = Shapes.OptionsOf(shape).Where(option => option.Type is "integer" or "number" or "boolean" or "text"
            or "choice" or "choice[]").ToList();
        if (options.Count > 0)
        {
            Theme.Heading(Shapes.TitleOf(shape.Name));
            foreach (var option in options)
            {
                DrawOption(shape, option, box);
            }
        }

        Theme.Heading("Material");
        if (Fields.Choice("##material", state.Material, "None", Materials()) is { } material)
        {
            state.Material = material.Trim();
        }

        ImGui.Dummy(new Vector2(0, 4));
        if (current is not { } block)
        {
            Hint("Drag a rectangle in the top, front or side view. Then drag its handles in another view for the depth.");
            return;
        }

        Theme.Heading("Position");
        if (Fields.Vector("##min", block.Min) is { } min)
        {
            box = new LevelBounds(min, min + block.Size);
        }

        Theme.Heading("Size");
        if (Fields.Vector("##size", block.Size) is { } size)
        {
            size = Layer.Mathematics.Vector3.Max(size, new Layer.Mathematics.Vector3(0.001f, 0.001f, 0.001f));
            box = new LevelBounds(block.Min, block.Min + size);
        }

        if (box != block || before != (state.Shape, state.Material, state.ShapeOptions.GetValueOrDefault(state.Shape)))
        {
            tool.Change(map, box);
        }

        if (state.PendingBlock is not { } pending)
        {
            return;
        }

        var preview = tool.Preview(map, pending);
        if (preview.Problem != null)
        {
            ImGui.Dummy(new Vector2(0, 2));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(Palette.Problem));
            ImGui.PushTextWrapPos();
            ImGui.TextUnformatted(preview.Problem);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
        }

        ImGui.Dummy(new Vector2(0, 4));
        if (ImGui.Button("Discard", new Vector2(-1, 30)))
        {
            tool.Cancel(map);
        }

        Theme.Tooltip(map.Keys.NameOf(MapKeys.Cancel));
    }

    private void DrawPicker(IReadOnlyList<OperationInfo> shapes)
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

        const int columns = 3;
        var width = MathF.Floor((ImGui.GetContentRegionAvail().X - Theme.Space * (columns - 1)) / columns);
        var size = new Vector2(width, 72);
        for (var i = 0; i < shapes.Count; i++)
        {
            if (i % columns != 0)
            {
                ImGui.SameLine();
            }

            var shape = shapes[i];
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton(shape.Name, size))
            {
                map.State.Shape = shape.Name;
            }

            Theme.Tooltip(shape.Description);
            var isChosen = map.State.Shape == shape.Name;
            var isHovered = ImGui.IsItemHovered();
            var list = ImGui.GetWindowDrawList();
            list.AddRectFilled(at, at + size, isChosen ? Theme.Color(Palette.Accent, 0.16f) : Theme.Color(isHovered ? Palette.Hover : Palette.Raised), 5);
            if (isChosen)
            {
                list.AddRect(at, at + size, Theme.Color(Palette.Accent, 0.9f), 5);
            }

            var center = at + new Vector2(width / 2, 28);
            Icons.DrawLines(list, IconOf(shape), center - new Vector2(22, 19), center + new Vector2(22, 19),
                Theme.Color(isChosen ? Palette.Accent : Palette.Text, isChosen ? 1 : 0.75f));
            var title = Shapes.TitleOf(shape.Name);
            var text = MathF.Min(Theme.Small, Theme.Small * (width - 6) / Math.Max(Theme.Width(title, Theme.Small), 1));
            Theme.Text(list, at + new Vector2((width - Theme.Width(title, text)) / 2, 53), title,
                Theme.Color(isChosen ? Palette.Accent : Palette.Text), text);
        }

        var others = Shapes.NotDrawable(map.Operations);
        if (others.Count > 0)
        {
            Hint($"Not drawn with the mouse, because a box does not describe them: {string.Join(", ", others.Select(shape => Shapes.TitleOf(shape.Name).ToLowerInvariant()))}. Commands can build them.");
        }
    }

    // The shape itself, built small and seen from above a corner. So a shape from any module has an icon.
    private IReadOnlyList<(Vector2, Vector2)> IconOf(OperationInfo shape)
    {
        if (_icons.TryGetValue(shape.Name, out var icon))
        {
            return icon;
        }

        var box = new LevelBounds(Layer.Mathematics.Vector3.Zero, new Layer.Mathematics.Vector3(3, 2.4f, 3));
        var plain = new Layer.Levels.Map.MapState();
        // Thirteen steps are a grey patch at this size.
        plain.ShapeOptions[shape.Name] = shape.Parameters.Where(option => option is { Type: "integer", Required: true })
            .Aggregate(PropertyMap.Empty, (map, option) => map.WithNumber(option.Name, 5));
        var lines = ShapePreview.Of(map.Documents, map.Editor, Shapes.Request(plain, shape, box)).Lines
            .Select(line => (Flat(line.From), Flat(line.To))).ToList();
        if (lines.Count > 0)
        {
            var min = lines.Aggregate(new Vector2(9e9f), (at, line) => Vector2.Min(at, Vector2.Min(line.Item1, line.Item2)));
            var max = lines.Aggregate(new Vector2(-9e9f), (at, line) => Vector2.Max(at, Vector2.Max(line.Item1, line.Item2)));
            var scale = 1 / Math.Max(max.X - min.X, max.Y - min.Y);
            var offset = (Vector2.One - (max - min) * scale) / 2;
            lines = lines.Select(line => ((line.Item1 - min) * scale + offset, (line.Item2 - min) * scale + offset)).ToList();
        }

        return _icons[shape.Name] = lines;

        static Vector2 Flat(Layer.Mathematics.Vector3 point)
        {
            return new Vector2((point.X - point.Z) * 0.87f, (point.X + point.Z) * 0.42f - point.Y);
        }
    }

    private void DrawOption(OperationInfo shape, OperationParameter option, LevelBounds box)
    {
        var json = Shapes.ValueOf(map.State, shape, option, box);
        var id = $"##{shape.Name}{option.Name}";
        var chosen = map.State.ShapeOptions.GetValueOrDefault(shape.Name, PropertyMap.Empty);
        PropertyMap? next = null;
        if (option.Type == "choice[]")
        {
            ImGui.AlignTextToFramePadding();
            Fields.Label(Words(option.Name));
            ImGui.NewLine();
            var active = json == null ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? [];
            var x = 0f;
            foreach (var word in option.Choices ?? [])
            {
                var on = active.Contains(word);
                var width = ImGui.CalcTextSize(word).X + 16;
                if (x > 0 && x + width < ImGui.GetContentRegionAvail().X)
                {
                    ImGui.SameLine(0, 4);
                }
                else
                {
                    x = 0;
                }

                x += width + 4;
                if (Toggle($"{word}{id}", on))
                {
                    var list = on ? active.Where(other => other != word) : active.Append(word);
                    next = chosen.With(option.Name, JsonSerializer.Serialize(list.ToList()));
                }

                Theme.Tooltip(option.Description);
            }
        }
        else
        {
            Fields.Label(Words(option.Name));
            switch (option.Type)
            {
                case "boolean":
                    var value = json == "true";
                    if (ImGui.Checkbox(id, ref value))
                    {
                        next = chosen.With(option.Name, value ? "true" : "false");
                    }

                    break;
                case "choice":
                    var current = json?.Trim('"') ?? "";
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo(id, current))
                    {
                        foreach (var word in option.Choices ?? [])
                        {
                            if (ImGui.Selectable(word, word == current))
                            {
                                next = chosen.WithText(option.Name, word);
                            }
                        }

                        ImGui.EndCombo();
                    }

                    break;
                case "text":
                    var text = json == null ? "" : JsonSerializer.Deserialize<string>(json) ?? "";
                    if (Fields.Text(id, text, "None") is { } typed)
                    {
                        next = typed.Length == 0 ? chosen.Without(option.Name) : chosen.WithText(option.Name, typed);
                    }

                    break;
                default:
                    var number = float.TryParse(json, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
                    if (Fields.Number(id, number) is { } entered)
                    {
                        next = chosen.WithNumber(option.Name, option.Type == "integer" ? MathF.Round(entered) : Math.Round(entered, 4));
                    }

                    break;
            }

            Theme.Tooltip(option.Description);
        }

        if (next != null)
        {
            map.State.ShapeOptions[shape.Name] = next;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The selection
    // ---------------------------------------------------------------------------------------------------------

    private void DrawSelection()
    {
        var objects = map.Session.Selection.Objects.Select(map.Scene.Find).OfType<SceneObject>().ToList();
        var single = objects.Count == 1 ? objects[0] : null;
        Title(single == null ? $"{objects.Count} objects" : single.Name);
        // Every field belongs to this selection. With another one it is another field, so half a word typed for one
        // object cannot end up in the next.
        ImGui.PushID(single?.Id.ToString() ?? "many");
        if (single != null)
        {
            Theme.Heading("Name");
            if (Fields.Text("##name", single.Name) is { } name)
            {
                Run(new { op = "arrange", objects = Selection, name = name.Trim() });
            }
        }

        if (map.SelectionBounds is { } box)
        {
            Theme.Heading("Position");
            if (Fields.Vector("##position", box.Min) is { } position)
            {
                map.Execute(new TranslateRequest { Objects = Selection, By = position - box.Min });
            }

            Theme.Tooltip("The lowest x, y and z of the box around it.");
            if (box.Size.Length() > 0)
            {
                Theme.Heading("Size");
                if (Fields.Vector("##size", box.Size) is { } size)
                {
                    map.Execute(new ResizeRequest { Objects = Selection, Min = box.Min, Max = box.Min + size });
                }
            }
        }

        var parts = Parts(objects);
        var solids = parts.Where(item => item.Class == null && item.Faces.Length > 0).ToList();
        if (solids.Count > 0)
        {
            Theme.Heading("Material");
            var used = solids.SelectMany(item => item.Faces).Select(face => face.Material).Distinct().Take(2).ToList();
            if (Fields.Choice("##material", used.Count == 1 ? used[0] : "", used.Count == 1 ? "None" : "Several", Materials()) is { } material)
            {
                Run(new { op = "set_material", objects = Selection, material = material.Trim() });
            }
        }

        DrawPlace(objects);
        if (single != null && single.Kind is LevelObjectKind.Entity or LevelObjectKind.Solid)
        {
            DrawEntity(single);
        }

        ImGui.PopID();
        ImGui.Dummy(new Vector2(0, 6));
        DrawActions(objects);
    }

    private void DrawPlace(List<SceneObject> objects)
    {
        if (objects.Any(item => item.Kind == LevelObjectKind.Layer))
        {
            return;
        }

        Theme.Heading("Layer");
        var layers = map.Scene.Objects.Where(item => item.Kind == LevelObjectKind.Layer).Select(item => item.Name).ToList();
        var current = objects.Select(item => map.Scene.Find(item.Layer)?.Name ?? "").Distinct().ToList();
        if (Fields.Choice("##layer", current.Count == 1 ? current[0] : "", current.Count == 1 ? "None" : "Several", [.. layers.Prepend("")]) is not { } layer)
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
        Run(steps);
    }

    private void DrawEntity(SceneObject item)
    {
        Theme.Heading("Entity class");
        if (Fields.Choice("##class", item.Class ?? "", "None", Classes()) is { } name && name.Trim().Length > 0)
        {
            Run(new { op = "set_entity", objects = Selection, @class = name.Trim() });
        }

        if (item.Class == null || !map.Document.Registry.TryGet<EntityClass>(item.Entity, out var entity))
        {
            return;
        }

        Theme.Heading("Properties");
        var half = MathF.Floor(ImGui.GetContentRegionAvail().X * 0.42f);
        foreach (var (key, json) in entity.Properties.ToList())
        {
            Fields.Label(key, half + Theme.Padding);
            var text = json.StartsWith('"') ? JsonSerializer.Deserialize<string>(json)! : json;
            if (Fields.Text($"##value{key}", text, "", -28) is { } changed)
            {
                Set(key, changed);
            }

            ImGui.SameLine(0, 4);
            if (ImGui.Button($"x##{key}", new Vector2(24, 0)))
            {
                Run(new { op = "set_entity", objects = Selection, unset = new[] { key } });
            }

            Theme.Tooltip($"Remove {key}");
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##add", "Add: name = value", ref _newProperty, 256);
        if (ImGui.IsItemDeactivatedAfterEdit() && _newProperty.Split('=', 2) is [var added, var value] && added.Trim().Length > 0)
        {
            Set(added.Trim(), value.Trim());
            _newProperty = "";
        }
    }

    private void Set(string key, string text)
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

        Run(new { op = "set_entity", objects = Selection, set = new Dictionary<string, object> { [key] = value } });
    }

    private void DrawActions(List<SceneObject> objects)
    {
        var actions = map.Actions;
        var width = MathF.Floor((ImGui.GetContentRegionAvail().X - Theme.Space) / 2);
        var size = new Vector2(width, 0);
        if (ImGui.Button("Duplicate", size))
        {
            actions.Duplicate();
        }

        Theme.Tooltip(map.Keys.NameOf(MapKeys.Duplicate));
        ImGui.SameLine();
        if (ImGui.Button("Turn 90°", size))
        {
            Run(new { op = "rotate", objects = Selection, axis = "y", degrees = 90, pivot = map.SelectionBounds?.Center ?? default });
        }

        Theme.Tooltip("Around the upright axis");
        if (objects.Any(item => item.Kind == LevelObjectKind.Group))
        {
            if (ImGui.Button("Ungroup", size))
            {
                actions.Ungroup();
            }
        }
        else
        {
            ImGui.BeginDisabled(objects.Count < 2);
            if (ImGui.Button("Group", size))
            {
                actions.Group();
            }

            ImGui.EndDisabled();
        }

        Theme.Tooltip(objects.Any(item => item.Kind == LevelObjectKind.Group) ? map.Keys.NameOf(MapKeys.Ungroup)
            : $"{map.Keys.NameOf(MapKeys.Group)}, with two objects or more");
        ImGui.SameLine();
        if (ImGui.Button("Delete", size))
        {
            actions.Delete();
        }

        Theme.Tooltip(map.Keys.NameOf(MapKeys.Delete));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Nothing selected
    // ---------------------------------------------------------------------------------------------------------

    private void DrawLevel()
    {
        Title(MapFiles.NameOf(map.Document));
        var visible = map.Scene.Objects.Count(item => item.HasGeometry);
        Hint(visible == 0 ? "An empty level." : $"{visible} {(visible == 1 ? "object" : "objects")}");
        if (map.Scene.VisibleBounds() is { } box)
        {
            Theme.Heading("Size of the level");
            ImGui.TextUnformatted($"{Fields.Format(box.Size.X)} × {Fields.Format(box.Size.Y)} × {Fields.Format(box.Size.Z)} m");
        }

        Theme.Heading("Getting around");
        var keys = map.Keys;
        var fly = string.Concat(((string[])[MapKeys.FlyForward, MapKeys.FlyLeft, MapKeys.FlyBack, MapKeys.FlyRight]).Select(keys.NameOf));
        Rows([
                     ("Draw a block", $"{keys.NameOf(MapKeys.ToolAction(BlockTool.ToolId))}, then drag"), ("Select", $"{keys.NameOf(MapKeys.ToolAction(SelectTool.ToolId))}, then click"), ("Zoom", "wheel"), ("Move the view", "right drag"),
                     ("Look and fly in 3D", $"right + {fly}"), ("Circle in 3D", "middle drag"), ("Show selection", keys.NameOf(MapKeys.Frame)),
                     ("One view, four views", keys.NameOf(MapKeys.Maximise)), ("Grid size", $"{keys.NameOf(MapKeys.GridSmaller)}  {keys.NameOf(MapKeys.GridLarger)}")
                 ]);
        if (OperatingSystem.IsMacOS())
        {
            Theme.Heading("On the touchpad");
            Rows([
                ("Circle in 3D", "two fingers"), ("Move the view", "Shift + two fingers"), ("Zoom", "pinch"), ("Turn the 3D view", "twist"),
                ("Show selection", "tap twice with two")
            ]);
        }

        void Rows((string, string)[] rows)
        {
            foreach (var (what, how) in rows)
            {
                Fields.Label(what, 156);
                ImGui.TextUnformatted(how);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Pieces
    // ---------------------------------------------------------------------------------------------------------

    private void Title(string text)
    {
        var at = ImGui.GetCursorScreenPos();
        var list = ImGui.GetWindowDrawList();
        list.PushClipRect(at, at + new Vector2(ImGui.GetContentRegionAvail().X, 24), true);
        Theme.Text(list, at, text, Theme.Color(Palette.Text), 18);
        list.PopClipRect();
        ImGui.Dummy(new Vector2(0, 20));
    }

    private void Hint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(Palette.Muted));
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>The one button of a panel that most people want.</summary>
    internal static bool Primary(Theme theme, string text, float width)
    {
        var palette = theme.Palette;
        ImGui.PushStyleColor(ImGuiCol.Button, Theme.Vector(palette.Accent));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Vector(palette.AccentHover));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.Vector(palette.AccentPressed));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(palette.Backdrop));
        var pressed = ImGui.Button(text, new Vector2(width, 30));
        ImGui.PopStyleColor(4);
        return pressed;
    }

    private bool Toggle(string text, bool on)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(on ? Palette.Accent : Palette.Text));
        ImGui.PushStyleColor(ImGuiCol.Button, on ? Theme.Vector(Palette.Accent, 0.16f) : Theme.Vector(Palette.Raised));
        var pressed = ImGui.Button(text);
        ImGui.PopStyleColor(2);
        return pressed;
    }

    private static string Words(string name)
    {
        var words = name.Replace('_', ' ');
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    private void Run(object request)
    {
        map.ExecuteJson(LevelJson.Serialize(request));
    }

    private List<SceneObject> Parts(List<SceneObject> objects)
    {
        var ids = objects.Select(item => item.Id).ToHashSet();
        return map.Scene.Objects.Where(item => map.Scene.IsIn(item, ids)).ToList();
    }

    private List<string> Materials()
    {
        return map.Scene.Objects.Where(item => item.Class == null).SelectMany(item => item.Faces).Select(face => face.Material)
            .Append("").Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private List<string> Classes()
    {
        return map.Scene.Objects.Select(item => item.Class).OfType<string>().Concat(MapWindow.EntityClasses)
            .Distinct().Order(StringComparer.Ordinal).ToList();
    }
}
