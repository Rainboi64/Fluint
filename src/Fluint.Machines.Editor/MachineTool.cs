//
// MachineTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>
///     What all tools for machines have in common. A click does something to the part under the mouse. While time stands still, dragging moves a machine by hand; while
///     it goes on, that is for the <see cref="MachineOverlay" />, which pulls and throws.
/// </summary>
/// <remarks>A tool only finds out what is meant. Operations change the level, and <see cref="IMachines" /> moves the parts, which never changes it.</remarks>
public abstract class MachineTool : IMapTool
{
    // Less movement than this between press and release, in points, is a shaky click and not a drag.
    private const float ClickReach = 4;

    // More lines than this say no more about how a part will move, and each costs time in every view.
    private const int MostLines = 600;

    private readonly IMachines? _machines;
    private readonly MachineVerb _verb;
    private Vector2 _pressed;
    private bool _isDown, _isPulling;

    // What is pulled by hand: the object, where it is held on it at rest, and a plane that faces the viewer.
    private (Entity Object, Double3 AtRest, Vector3 Plane)? _hand;

    private protected MachineTool(MachineVerb verb, IMachines? machines, IRoundEdges? edges, ILocalizationManager? texts)
    {
        (_verb, _machines, Texts, Axes) = (verb, machines, texts, new AxisFinder(edges));
    }

    private protected ILocalizationManager? Texts
    {
        get;
    }

    private protected AxisFinder Axes
    {
        get;
    }

    private protected MachineVerb Verb => _verb;

    /// <summary>Seconds, for what moves on the screen.</summary>
    private protected double Now
    {
        get;
        private set;
    }

    /// <summary>What the mouse is on, or null.</summary>
    private protected MapHit? Pointed
    {
        get;
        private set;
    }

    public string Id => _verb.IdOf();

    public string Title => Texts.TitleOf(_verb);

    public PanelIcon Icon => JointIcons.Of(_verb);

    public string About => Texts.AboutOf(_verb);

    public string OtherWords => Texts.WordsFor(_verb);

    /// <summary>The other tools, and what the keys of the axes do.</summary>
    public virtual IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        return [MachineSlices.Parent(Texts)];
    }

    public ToolGroup Group => MachineVerbs.GroupOf(Texts);

    public Key Shortcut => Key.Unknown;

    public int Order => 30 + (int)_verb;

    // ---------------------------------------------------------------------------------------------------------
    // What each tool does
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>What a click would do now, for the line at the bottom.</summary>
    private protected abstract string HintFor(IMapContext context);

    /// <summary>The mouse is somewhere, or nowhere. The machine stands still.</summary>
    private protected abstract void Point(IMapContext context, Vector2 point, MapHit? hit);

    /// <summary>The mouse was clicked where <see cref="Point" /> was called last.</summary>
    /// <param name="context">The editor.</param>
    /// <param name="withShift">Whether Shift was held.</param>
    private protected abstract void Click(IMapContext context, bool withShift);

    private protected abstract void DrawMarks(IMapContext context, IMapPainter painter);

    /// <summary>A key of the axes was pressed.</summary>
    private protected virtual bool TurnTo(IMapContext context, Double3 axis)
    {
        return false;
    }

    /// <summary>Forgets what was clicked. False when there was nothing.</summary>
    private protected abstract bool Forget();

    // ---------------------------------------------------------------------------------------------------------
    // The frame
    // ---------------------------------------------------------------------------------------------------------

    public string Hint(IMapContext context)
    {
        if (_machines == null)
        {
            return Texts.Text("no_engine", "The module that runs machines is not loaded.");
        }

        return _isPulling ? Texts.Text("hint.pull", "The machine follows the hand. Stop puts everything back.")
            : context.Document.Motion.State switch
            {
                MotionState.Playing => Texts.Text("hint.playing", "Drag anything that moves, and let go to throw it. Stop puts everything back."),
                MotionState.Stopped => HintFor(context),
                _ => Texts.Text("hint.running", "Drag a part to move it by hand. Stop the machine to build on it.")
            };
    }

    public virtual bool TakesScroll(IMapContext context)
    {
        return false;
    }

    // With these tools problems are made and repaired, one click after the other.
    public bool LeavesNotes(IMapContext context)
    {
        return !_isPulling && !HasBegun;
    }

    /// <summary>Whether something was clicked and the next click belongs to it.</summary>
    private protected virtual bool HasBegun => false;

    public bool GiveUp(IMapContext context)
    {
        return Forget();
    }

    public void Cancel(IMapContext context)
    {
        (_hand, _isDown, _isPulling, Pointed) = (null, false, false, null);
        Forget();
    }

    public void Update(IMapContext context, InputFrame input)
    {
        Now += input.Time; // That is the time since the last frame.
        if (input.KeyboardAvailable && input.IsKeyJustPressed(Key.Escape))
        {
            var had = Forget() || _isDown;
            (_hand, _isDown, _isPulling) = (null, false, false);
            if (!had)
            {
                context.State.Tool = "select";
            }

            input.ConsumeAll();
            return;
        }

        var isStopped = context.Document.Motion.State == MotionState.Stopped;
        if (!isStopped)
        {
            Forget();
        }

        if (!_isDown)
        {
            var isFree = context.HasPointer && input.MouseAvailable;
            Pointed = isFree && isStopped && AxisFinder.Under(context, input.Pointer) is [var first, ..] ? first : null;
            if (isStopped)
            {
                Point(context, isFree ? input.Pointer : new Vector2(float.NaN, float.NaN), Pointed);
                PressAxis(context, input);
            }

            if (isFree && input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                (_isDown, _pressed) = (true, input.Pointer);
                _hand = Grab(context, input.Pointer);
                input.ConsumeMouse();
            }

            return;
        }

        if (!_isPulling && _hand != null && Vector2.Distance(_pressed, input.Pointer) >= ClickReach)
        {
            _isPulling = true;
            Forget();
        }

        if (_isPulling)
        {
            Pull(context, input.Pointer);
        }

        if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            var isClick = !_isPulling && Vector2.Distance(_pressed, input.Pointer) < ClickReach;
            (_isDown, _isPulling, _hand) = (false, false, null);
            if (isClick && isStopped)
            {
                Click(context, input.Raw.IsKeyHeld(Key.LeftShift) || input.Raw.IsKeyHeld(Key.RightShift));
            }
        }

        input.ConsumeMouse();
    }

    // The same keys as while something moves.
    private void PressAxis(IMapContext context, InputFrame input)
    {
        ReadOnlySpan<Key> others = [Key.LeftControl, Key.RightControl, Key.LeftSuper, Key.RightSuper, Key.LeftAlt, Key.RightAlt, Key.LeftShift, Key.RightShift];
        if (!input.KeyboardAvailable || IsAnyHeld(others))
        {
            return;
        }

        foreach (var (key, axis) in (ReadOnlySpan<(Key, Double3)>)[(Key.X, new Double3(1, 0, 0)), (Key.Y, new Double3(0, 1, 0)), (Key.Z, new Double3(0, 0, 1))])
        {
            if (input.IsKeyJustPressed(key) && TurnTo(context, axis))
            {
                input.ConsumeKeyboard();
                return;
            }
        }

        bool IsAnyHeld(ReadOnlySpan<Key> keys)
        {
            foreach (var key in keys)
            {
                if (input.Raw.IsKeyHeld(key))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand
    // ---------------------------------------------------------------------------------------------------------

    private (Entity, Double3, Vector3)? Grab(IMapContext context, Vector2 pointer)
    {
        var hits = AxisFinder.Under(context, pointer);
        if (_machines == null || context.Document.Motion.State == MotionState.Playing || hits.Count == 0 || !context.Document.Registry.TryGetEntity(hits[0].Id, out var entity))
        {
            return null;
        }

        var part = context.Document.Motion.PartOf(entity);
        var plane = hits[0].Point;
        return (entity, part?.Motion.Back(plane) ?? plane, plane);
    }

    private void Pull(IMapContext context, Vector2 pointer)
    {
        if (_hand is not { } hand || _machines == null)
        {
            return;
        }

        if (context.Document.Motion.State == MotionState.Playing)
        {
            _hand = null; // Somebody else has begun to play it, and this would stop that.
            return;
        }

        var (view, document) = (context.View, context.Document);
        var ray = view.RayAt(pointer);
        var target = ray.At(Vector3.Dot(hand.Plane - ray.Origin, view.Forward) / Vector3.Dot(ray.Direction, view.Forward));
        var held = document.Motion.PartOf(hand.Object) is { } part ? part.Motion.Moved(hand.AtRest) : hand.AtRest;
        try
        {
            var result = _machines.Drag(document, hand.Object, held.ToVector3(), target);
            if (result is { Arrived: false, Reason: { } reason })
            {
                context.Say(reason);
            }
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Message, true);
            _hand = null;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (!_isPulling && context.Document.Motion.State == MotionState.Stopped)
        {
            DrawMarks(context, painter);
        }
    }

    /// <summary>The edges of a part, the long ones when there are many: they show the form. The sides of circles are short and many.</summary>
    private protected static List<(Double3 From, Double3 To)> LinesOf(LevelDocument document, Entity part)
    {
        var lines = new List<(Double3 From, Double3 To)>();
        foreach (var piece in document.AllMembersOf(part).Prepend(part).SelectMany(entity => document.PiecesOf(entity)).Where(piece => !piece.IsPoint))
        {
            var solid = piece.Solid!;
            foreach (var edge in solid.Topology.Edges)
            {
                lines.Add((piece.Pose.ToWorld(solid.Position(edge.A)), piece.Pose.ToWorld(solid.Position(edge.B))));
            }
        }

        return lines.Count > MostLines ? [.. lines.OrderByDescending(line => (line.To - line.From).LengthSquared).Take(MostLines)] : lines;
    }

    private protected static void DrawAxis(IMapPainter painter, FoundAxis found, ThemeColor color)
    {
        if (found.IsEdge)
        {
            painter.Line(found.From.ToVector3(), found.To.ToVector3(), color, 3);
            return;
        }

        if (found.IsRound)
        {
            DrawCircle(painter, found.Point, found.Axis, found.Radius, color);
        }

        var reach = found.Axis * (24 * painter.View.MetresPerPoint(found.Point.ToVector3()));
        painter.Line((found.Point - reach).ToVector3(), (found.Point + reach).ToVector3(), color, 1.5f);
    }

    private static void DrawCircle(IMapPainter painter, Double3 center, Double3 axis, double radius, ThemeColor color)
    {
        const int sides = 32;
        var (u, v) = PolygonMath.PlaneAxes(axis);
        for (var i = 0; i < sides; i++)
        {
            painter.Line(On(i), On(i + 1), color, 2.5f);
        }

        Vector3 On(int side)
        {
            var (sin, cos) = Math.SinCos(side * Math.Tau / sides);
            return (center + (u * cos + v * sin) * radius).ToVector3();
        }
    }
}
