//
// CombineTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Editor.Map.Tools;

/// <summary>What becomes of the selected blocks.</summary>
public sealed record CombineChoice
{
    [Value("Join: they become one block. Overlap: only what all of them share stays. Subtract: one of them loses the space of the others.")]
    public SolidCombining How { get; init; } = SolidCombining.Join;

    [Value("Leaves the other blocks where they are. An overlap is then a new block.")]
    public bool Keep { get; init; }
}

/// <summary>Join, overlap or subtract blocks. The result is there to see at once; a click takes it.</summary>
/// <remarks>
///     It only finds out what is meant. The operations <c>join</c>, <c>overlap</c> and <c>subtract</c> do the work: for the preview in a transaction
///     that is always taken back, and once more at the end. So the undo step is the same as that of a command.
/// </remarks>
public sealed class CombineTool(ILocalizationManager? texts = null) : IMapTool, IToolSettings
{
    public const string ToolId = "combine";

    // More lines than this say no more about what was there, and each costs time in every view.
    private const int MostLines = 2000;

    // So many of the blocks are on the wheel to choose from.
    private const int MostOnWheel = 8;

    private const string SubtractId = "subtract";

    // The cosine of the angle between two faces that look like one round surface.
    private const double Round = 0.94;

    // What is combined, in the order of the selection. Empty while there are fewer than two blocks.
    private IReadOnlyList<StableId> _objects = [];

    // What was selected before, which can be a group with all of them.
    private LevelSelection _selected = LevelSelection.Empty;
    private List<OldLine> _lines = [];

    // Asked for before, because some of them are not there while the result is shown.
    private Dictionary<StableId, string> _names = [];
    private CombineChoice? _applied;
    private bool _isRefused;

    // Which of the objects the others are taken away from.
    private int _base;
    private int _appliedBase;
    private Vector2 _pointer;
    private long _revision;
    private string _view = "";

    public string Id => ToolId;

    public string Title => texts.Text("tool.combine", "Combine");

    public PanelIcon Icon => Icons.Combine;

    /// <summary>It has two keys at once, see <see cref="MapKeys.Combine" />.</summary>
    public Key Shortcut => Key.Unknown;

    public int Order => 15;

    private bool IsRunning => _objects.Count > 0;

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        return IsRunning
            ? texts.Text("combine.hint.running", "Scroll: join, overlap or subtract   Shift and click: one block more or less   Click or {0}: done   Right click or {1}: take it back",
                keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel))
            : context.Session.Selection.Objects.Length == 0 ? texts.Text("combine.hint.first", "Click the first block")
            : texts.Text("combine.hint.second", "Click the block to combine it with   {0}: give up", keys.NameOf(MapKeys.Cancel));
    }

    public string? OtherWords => texts.Text("tool.combine.words", "boolean union difference intersection");

    public IReadOnlyList<PanelAction> ActionsOf(IMapContext context)
    {
        return IsRunning ? [ToolKeys.GiveUp(context, texts), ToolKeys.Done(context, texts)] : [];
    }

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var slices = new List<WheelSlice>
        {
            How(SolidCombining.Join, "join", texts.Text("combine.join", "Join"), Key.J, WheelPlace.Up),
            How(SolidCombining.Overlap, "overlap", texts.Text("combine.overlap", "Overlap"), Key.O, WheelPlace.UpRight),
            How(SolidCombining.Subtract, SubtractId, texts.Text("wheel.subtract", "Subtract"), Key.S, WheelPlace.Right)
        };
        if (choice.How != SolidCombining.Join)
        {
            slices.Add(new WheelSlice("keep", choice.Keep ? texts.Text("wheel.keep.not", "Take the others") : texts.Text("wheel.keep", "Keep the others"), Key.K, () => Keep(context, "keep", choice.Keep ? "false" : "true")) { Place = WheelPlace.DownLeft });
        }

        if (!IsRunning)
        {
            return slices;
        }

        slices.Add(WheelWords.Done(texts, () => Finish(context)));
        // Which one loses the space of the others.
        List<string> names = [.. _objects.Take(MostOnWheel).Select(id => _names.GetValueOrDefault(id, ""))];
        var letters = WheelChoices.LettersOf(names);
        slices.AddRange(WheelChoices.Of(SubtractId, names.Select((name, index) => (index.ToString(CultureInfo.InvariantCulture), texts.Text("wheel.subtract.from", "From {0}", name), letters[index], index)),
            index => choice.How == SolidCombining.Subtract && index == _base, index =>
            {
                _base = index;
                SetHow(context, SolidCombining.Subtract);
            }));
        return slices;

        WheelSlice How(SolidCombining how, string id, string title, Key letter, WheelPlace place)
        {
            // Which one it is taken from is behind it, and is the one that was chosen last.
            return new WheelSlice(id, title, letter, how == SolidCombining.Subtract && IsRunning ? null : () => SetHow(context, how)) { Place = place, IsSet = choice.How == how };
        }
    }

    public bool TakesScroll(IMapContext context)
    {
        return IsRunning;
    }

    public bool LeavesView(IMapContext context)
    {
        return IsRunning;
    }

    public bool GiveUp(IMapContext context)
    {
        Leave(context);
        return true;
    }

    public void Cancel(IMapContext context)
    {
        Stop(context);
    }

    public void Update(IMapContext context, InputFrame input)
    {
        _pointer = input.Pointer;
        var keys = MapKeys.Of(context);
        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            Leave(context);
            input.ConsumeAll();
            return;
        }

        if (!IsRunning && !Start(context))
        {
            Choose(context, input);
            return;
        }

        if (context.Document.Revision != _revision && !IsStillThere(context))
        {
            return;
        }

        _view = context.HasPointer ? context.View.Id : _view;
        if (context.Scroll != 0)
        {
            Scroll(context);
        }

        var isClicked = context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left);
        if (isClicked && input.Raw.IsShiftHeld())
        {
            ChooseMore(context, input);
            input.ConsumeAll();
            return;
        }

        Show(context);
        if (IsRunning && (isClicked || keys.IsPressed(input, MapKeys.Build, true)))
        {
            Finish(context);
            input.ConsumeAll();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Which blocks
    // ---------------------------------------------------------------------------------------------------------

    private void Choose(IMapContext context, InputFrame input)
    {
        if (!context.HasPointer || !input.MouseAvailable)
        {
            return;
        }

        context.Hovered = At(context, input);
        if (input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            Toggle(context, context.Hovered);
            input.ConsumeMouse();
        }
    }

    // What is under the mouse is meant as it was before, not in the result that is shown.
    private void ChooseMore(IMapContext context, InputFrame input)
    {
        Stop(context);
        Toggle(context, At(context, input));
    }

    private static StableId At(IMapContext context, InputFrame input)
    {
        return SelectTool.Choices(context, context.Pick(input.Pointer), input.Raw.IsAltHeld()).FirstOrDefault();
    }

    private static void Toggle(IMapContext context, StableId id)
    {
        var selected = context.Session.Selection.Objects;
        if (!id.IsNone)
        {
            context.Session.Selection = selected.Contains(id) ? LevelSelection.Of(selected.Where(other => other != id)) : LevelSelection.Of([.. selected, id]);
        }
    }

    /// <summary>Whether there is enough in the selection to combine.</summary>
    internal static bool HasSeveral(IMapContext context)
    {
        return SolidsOf(context.Document, context.Session.Selection.Objects).Take(2).Count() == 2;
    }

    private static IEnumerable<Entity> SolidsOf(LevelDocument document, IEnumerable<StableId> ids)
    {
        foreach (var id in ids)
        {
            if (!document.Registry.TryGetEntity(id, out var entity))
            {
                continue;
            }

            switch (document.KindOf(entity))
            {
                case LevelObjectKind.Solid:
                    yield return entity;
                    break;
                case LevelObjectKind.Group:
                    foreach (var member in document.AllMembersOf(entity).Where(member => document.KindOf(member) == LevelObjectKind.Solid))
                    {
                        yield return member;
                    }

                    break;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The preview
    // ---------------------------------------------------------------------------------------------------------

    private bool Start(IMapContext context)
    {
        if (!HasSeveral(context))
        {
            return false;
        }

        if (!DragStart.Begin(context, ToolId))
        {
            context.State.Tool = SelectTool.ToolId; // The line at the bottom says who else is working on them.
            return false;
        }

        context.Say("");
        _selected = context.Session.Selection;
        _objects = _selected.Objects.Length > 1 ? [.. _selected.Objects] : [.. SolidsOf(context.Document, _selected.Objects).Select(context.Document.IdOf)];
        (_applied, _isRefused, _base, _view, _revision) = (null, false, 0, context.View.Id, context.Document.Revision);
        _lines = LinesOf(context.Document, _objects);
        _names = _objects.ToDictionary(id => id, id => context.Document.Registry.TryGetEntity(id, out var entity) ? context.Document.NameOf(entity) : "");
        return true;
    }

    private static List<OldLine> LinesOf(LevelDocument document, IEnumerable<StableId> ids)
    {
        var lines = new List<OldLine>();
        foreach (var piece in SolidsOf(document, ids).SelectMany(entity => document.PiecesOf(entity)).Where(piece => !piece.IsPoint))
        {
            var solid = piece.Solid!;
            var normals = solid.Faces.ToDictionary(face => face.Id, solid.Normal);
            foreach (var half in solid.Topology.HalfEdges.Where(half => half.Twin < 0 || half.From < half.To))
            {
                var normal = normals[half.FaceId];
                var other = half.Twin < 0 ? -normal : normals[solid.Topology.HalfEdges[half.Twin].FaceId];
                if (half.Twin < 0 || solid.Topology.HalfEdges[half.Twin].FaceId != half.FaceId)
                {
                    lines.Add(new OldLine(piece.Pose.ToWorld(solid.Position(half.From)).ToVector3(), piece.Pose.ToWorld(solid.Position(half.To)).ToVector3(),
                        piece.Pose.DirectionToWorld(normal).ToVector3(), piece.Pose.DirectionToWorld(other).ToVector3(), Double3.Dot(normal, other) < Round));
                }
            }
        }

        return lines.Count <= MostLines ? lines
            : [.. lines.OrderByDescending(line => line.IsSharp).ThenByDescending(line => (line.To - line.From).LengthSquared()).Take(MostLines)];
    }

    // Somebody else has done something. If it was to these blocks, their version stays.
    private bool IsStillThere(IMapContext context)
    {
        if (!TakeBack(context))
        {
            return false;
        }

        if (_objects.Any(id => !context.Document.Registry.TryGetEntity(id, out _)))
        {
            Leave(context);
            context.Say(texts.Text("combine.gone", "Stopped, because somebody else deleted one of the blocks."), true);
            return false;
        }

        (_applied, _lines) = (null, LinesOf(context.Document, _objects));
        return true;
    }

    private void Show(IMapContext context)
    {
        var choice = ChoiceOf(context);
        if (choice == _applied && _base == _appliedBase)
        {
            return;
        }

        if (!TakeBack(context))
        {
            return;
        }

        // When it is refused, the line at the bottom says why, and the blocks are shown as they are.
        var wasRefused = _isRefused;
        (_applied, _appliedBase) = (choice, _base);
        var result = context.ExecuteJson(RequestOf(choice));
        _isRefused = result == null;
        if (result != null)
        {
            SelectResult(context, _objects, choice, result);
            if (wasRefused && result.Warnings.Count == 0)
            {
                context.Say("");
            }
        }

        _revision = context.Document.Revision;
    }

    private void Finish(IMapContext context)
    {
        if (_isRefused)
        {
            _applied = null; // The next frame tries again, and says again why it does not work.
            return;
        }

        // Once more by itself, so that this step is called what it did.
        var (choice, objects) = (ChoiceOf(context), _objects);
        var request = RequestOf(choice);
        Stop(context);
        if (context.ExecuteJson(request) is { } result)
        {
            SelectResult(context, objects, choice, result);
        }

        context.State.Tool = SelectTool.ToolId;
    }

    private void SelectResult(IMapContext context, IReadOnlyList<StableId> objects, CombineChoice choice, EditResult result)
    {
        var kept = choice switch
        {
            { How: SolidCombining.Overlap, Keep: true } => [],
            { How: SolidCombining.Subtract } => objects.Skip(_appliedBase).Take(1),
            _ => objects.Where(id => context.Document.Registry.TryGetEntity(id, out _))
        };
        context.Session.Selection = LevelSelection.Of(kept.Concat(result.Created.Select(created => created.Id)).Distinct().ToList());
    }

    private string RequestOf(CombineChoice choice)
    {
        var names = _objects.Select(id => id.ToString()).ToList();
        return choice.How switch
        {
            SolidCombining.Join => LevelJson.Serialize(new { op = "join", objects = names }),
            SolidCombining.Overlap => LevelJson.Serialize(new { op = "overlap", objects = names, keep = choice.Keep }),
            _ => LevelJson.Serialize(new { op = "subtract", objects = new[] { names[_base] }, with = names.Where((_, index) => index != _base), keep = choice.Keep })
        };
    }

    /// <summary>The blocks are as they were, and the transaction stays open. False when it is over, because somebody else changed them.</summary>
    private bool TakeBack(IMapContext context)
    {
        if (context.Editor.Rollback(context.Session, true).Warnings is not [var kept, ..])
        {
            context.Session.Selection = _selected;
            _revision = context.Document.Revision;
            return true;
        }

        Leave(context);
        context.Say(texts.Text("combine.stopped", "Stopped. {0}", kept), true);
        return false;
    }

    private void Stop(IMapContext context)
    {
        if (!IsRunning)
        {
            return;
        }

        if (context.Session.History.Transaction != null)
        {
            context.Editor.Rollback(context.Session);
        }

        context.Session.Selection = LevelSelection.Of(_selected.Objects.Where(id => context.Document.Registry.TryGetEntity(id, out _)));
        (_objects, _lines, _applied, _isRefused) = ([], [], null, false);
    }

    private void Leave(IMapContext context)
    {
        Stop(context);
        context.State.Tool = SelectTool.ToolId;
        context.Say("");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Which way
    // ---------------------------------------------------------------------------------------------------------

    // One after the other: join, overlap, and each of them without the others.
    private void Scroll(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var count = 2 + _objects.Count;
        var now = choice.How switch { SolidCombining.Join => 0, SolidCombining.Overlap => 1, _ => 2 + _base };
        var next = ((now + context.Scroll) % count + count) % count;
        _base = Math.Max(next - 2, 0);
        SetHow(context, next switch { 0 => SolidCombining.Join, 1 => SolidCombining.Overlap, _ => SolidCombining.Subtract });
    }

    private string LabelOf(IMapContext context)
    {
        return ChoiceOf(context).How switch
        {
            SolidCombining.Join => texts.Text("combine.join", "Join"),
            SolidCombining.Overlap => texts.Text("combine.overlap", "Overlap"),
            _ when _objects.Count == 2 => texts.Text("combine.subtract", "{0} without {1}", NameOf(_base), NameOf(1 - _base)),
            _ => texts.Text("combine.subtract.several", "{0} without the others", NameOf(_base))
        };

        string NameOf(int index)
        {
            return _names.GetValueOrDefault(_objects[index], "");
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (!IsRunning)
        {
            return;
        }

        // What was there, thin, so that it can be seen what is gone.
        CanvasColor color = (CanvasColor)ThemeColor.Pending with { Opacity = 0.45f };
        var view = painter.View;
        foreach (var line in _lines)
        {
            // Of something round only the rim, where one of the two faces looks away.
            var look = view.IsFlat ? view.Forward : line.From - view.Camera.Position;
            if (line.IsSharp || Vector3.Dot(line.Normal, look) > 0 != Vector3.Dot(line.Other, look) > 0)
            {
                painter.Line(line.From, line.To, color, 1);
            }
        }

        if (painter.View.Id == _view)
        {
            painter.Label(_pointer + new Vector2(0, 34), LabelOf(context), _isRefused ? ThemeColor.Problem : ThemeColor.Accent);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The settings
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>What was chosen is kept with the other choices for building, so that it outlives the module.</summary>
    private static CombineChoice ChoiceOf(IMapContext context)
    {
        var values = DescribedValues.Of(typeof(CombineChoice));
        var choice = new CombineChoice();
        foreach (var (name, json) in context.State.ShapeOptions.GetValueOrDefault(ToolId, PropertyMap.Empty))
        {
            if (values.Find(name) != null)
            {
                using var value = JsonDocument.Parse(json);
                values.Set(choice, name, value.RootElement);
            }
        }

        return choice;
    }

    /// <summary>What the tool does when it is chosen next, or from now on when it is in use.</summary>
    internal static void SetHow(IMapContext context, SolidCombining how)
    {
        Keep(context, "how", DescribedValues.Of(typeof(CombineChoice)).Get(new CombineChoice { How = how }, "how")!);
    }

    private static void Keep(IMapContext context, string name, string json)
    {
        context.State.ShapeOptions[ToolId] = context.State.ShapeOptions.GetValueOrDefault(ToolId, PropertyMap.Empty).With(name, json);
    }

    public IReadOnlyList<ToolSetting> SettingsOf(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var values = DescribedValues.Of(typeof(CombineChoice));
        return
        [
            .. values.Values.Where(info => info.Name != "keep" || choice.How != SolidCombining.Join)
                .Select(info => new ToolSetting(info, values.Get(choice, info.Name)))
        ];
    }

    public string? Set(IMapContext context, string name, string json)
    {
        using var value = JsonDocument.Parse(json);
        if (DescribedValues.Of(typeof(CombineChoice)).Check(name, value.RootElement) is { } problem)
        {
            return problem;
        }

        Keep(context, name, json);
        return null;
    }

    public string? ProblemOf(IMapContext context)
    {
        return null;
    }

    /// <summary>An edge of a block as it was, with the directions of its two faces.</summary>
    private readonly record struct OldLine(Vector3 From, Vector3 To, Vector3 Normal, Vector3 Other, bool IsSharp);
}
