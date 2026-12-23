//
// SketchTool.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Base.Viewport;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Gizmos;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Tools.Sketching;
using Fluint.Layer.Editor.Tools.Sketching.Shapes;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.EntityComponentSystem;
using Fluint.Layer.Graphics;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools.Sketching;

/// <summary>
///     Drag on the ground plane to draw a polygon; scroll while dragging to change its segment count (Draw
///     mode) or depth (Extend mode); the middle mouse button switches between the two modes.
/// </summary>
[Tool("Sketch Tool", "./assets/tools/sketch_tool_48px.png")]
public class SketchTool : ITool
{
    // What one viewport is in the middle of doing with this tool.
    private sealed class SketchToolState : IState
    {
        public readonly List<(ISketch, int)> SelectedVertices = [];
        public (ISketch Sketch, INode Node) ActiveSketch = (null, null);
        public Vector3 DragStart = Vector3.Zero;
        public Vector3 IntersectionPoint = Vector3.Zero;
        public bool IsDragging;
        public SketchMode Mode = SketchMode.Draw;
    }

    // The handles drawn on each sketch. Sketches and the gizmo provider are shared by every viewport, so this
    // is shared too.
    private readonly Dictionary<ISketch, IGizmo[]> _gizmos = [];
    private readonly ModulePacket _packet;
    private readonly IGizmoProvider _provider;
    private readonly ILogger _logger;
    private readonly ISketchSystem _system;
    private readonly IWorld _world;

    // Tool settings: the values the next polygon starts with, wherever it is drawn.
    private int _defaultSegments = 16;
    private float _defaultDepth = 0;

    public SketchTool(ModulePacket packet)
    {
        _packet = packet;
        _logger = packet.GetSingleton<ILogger>();
        _provider = packet.GetSingleton<IGizmoProvider>();
        _world = packet.GetSingleton<IWorld>();
        _system = _world.GetSystem<ISketchSystem, ISketch>();
    }

    public void Activate(IViewportContext context)
    {
        context.AddState(new SketchToolState());
    }

    public void Deactivate(IViewportContext context)
    {
        context.RemoveState<SketchToolState>();

        // The handles are only useful while sketching.
        foreach (var gizmos in _gizmos.Values)
        {
            foreach (var gizmo in gizmos)
            {
                _provider.Gizmos.Remove(gizmo);
            }
        }

        _gizmos.Clear();
    }

    private static Vector3 IntersectViewPlane(Ray ray, ICamera camera)
    {
        var ground = new Plane(Vector3.Zero,
            // Or Vector3.UP for using the XY Grid
            Vector3.Up
            // camera.Front
        );
        Collision.RayIntersectsPlane(ref ray, ref ground, out Vector3 intersect);
        return intersect;
    }

    public void Tick(IViewportContext context, InputFrame input)
    {
        var state = context.GetState<SketchToolState>();

        DrawGizmos();

        // Start dragging: the press is an edge, so this runs once per drag.
        if (input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            var ray = ViewportPicking.RayThrough(context, input.Pointer);
            state.DragStart = IntersectViewPlane(ray, context.Camera);
            state.IsDragging = true;

            Pick(state, ray);
            input.ConsumeMouse();
        }

        // Dragging: the held button is a level, so this runs every frame until it comes up.
        else if (state.IsDragging && input.IsMouseButtonHeld(MouseButton.Left))
        {
            Dragging(context, input, state);
            input.ConsumeMouse();
        }

        // Stop dragging
        else if (state.IsDragging)
        {
            state.ActiveSketch = (null, null);
            state.SelectedVertices.Clear();
            state.IntersectionPoint = Vector3.Zero;
            state.IsDragging = false;
        }

        // Toggle mode: once per press of the middle button.
        if (input.IsMouseButtonJustPressed(MouseButton.Middle))
        {
            state.Mode = state.Mode == SketchMode.Extend ? SketchMode.Draw : SketchMode.Extend;
            input.ConsumeMouse();
        }
    }

    private bool Pick(SketchToolState state, Ray ray)
    {
        // var rayLine = _packet.CreateScoped<IGizmoLine>();
        // rayLine.Start = ray.Position - ray.Direction * 10;
        // rayLine.End = ray.Position + ray.Direction * 10;
        // rayLine.Color = Color.Red;
        // rayLine.Width = 1;
        // _provider.Gizmos.Add(rayLine);
        
        // Test for selection
        if (!_system.Pick(ray, out IEnumerable<ISketch> items))
        {
            return false;
        }

        var sketches = items as ISketch[] ?? items.ToArray();
        _logger.Information("Picked {0} sketches.", sketches.Length);
            
        foreach (var sketch in sketches)
        {
            for (var i = 0; i < sketch.Vertices.Length; i += 2)
            {
                var cur = sketch.Vertices[i];
                var next = sketch.Vertices[i + 1];

                if (Collision.RayIsCloseToSegment(ray, cur, next, 0.1f, out var intersection))
                {
                    state.IntersectionPoint = intersection;
                    state.SelectedVertices.Add((sketch, i));
                    state.SelectedVertices.Add((sketch, i + 1));
                }
            }
        }

        return true;
    }

    private void Dragging(IViewportContext context, InputFrame input, SketchToolState state)
    {
        var ray = ViewportPicking.RayThrough(context, input.Pointer);
        var point = IntersectViewPlane(ray, context.Camera);
        
        var snappedStart = Snap(state.DragStart, context.Grid);
        var snappedEnd = Snap(point, context.Grid);

        var radiusVector = snappedEnd - snappedStart;
        if (radiusVector.Length() < 0.1f)
        {
            if (state.ActiveSketch.Sketch is null)
            {
                return;
            }

            _system.Purge(state.ActiveSketch.Sketch);
            state.ActiveSketch.Sketch = null;

            return;
        } 
        
        if (state.SelectedVertices.Count > 0)
        {
            foreach (var (sketch, index) in state.SelectedVertices)
            {
                var previous = index == 0 ? sketch.Vertices.Length - 1 : index - 1;
                var next = index == sketch.Vertices.Length - 1 ? 0 : index + 1;
                
                sketch.Vertices[previous] = snappedEnd;
                sketch.Vertices[index] = snappedEnd;
                sketch.Vertices[next] = snappedEnd;

                sketch.UpdateBoundingBox();
            }
        }
        else if (state.ActiveSketch.Sketch is null)
        {
            CreatePolygon(state, snappedStart, snappedEnd);
        }
        else
        {
            UpdatePolygon(input, state, snappedEnd);
        }
    }

    private void UpdatePolygon(InputFrame input, SketchToolState state, Vector3 snappedPoint)
    {
        var polygon = (IPolygon)state.ActiveSketch.Sketch;
        polygon!.Corner = snappedPoint;
        
        if (input.ScrollDelta.IsZero)
        {
            return;
        }

        switch (state.Mode)
        {
            case SketchMode.Draw:
                var newSegments = _defaultSegments + (int)input.ScrollDelta.Y;
                if (newSegments < 0)
                {
                    break;
                }

                _defaultSegments = newSegments;
                polygon.Segments = newSegments;
                
                state.ActiveSketch.Node.Name = PolygonNameGenerator.GenerateNodeName(_defaultSegments);
                break;
            case SketchMode.Extend:
                var newDepth = input.ScrollDelta.Y;

                _defaultDepth = newDepth;
                polygon.Depth = newDepth; 
                break;
        }
    }

    private void DrawGizmos()
    {
        foreach (var sketch in _system.Sketches)
        {
            switch (sketch)
            {
                case IPolygon circle when !_gizmos.ContainsKey(sketch):
                {
                    var line = _packet.CreateScoped<IGizmoLine>();
                    line.Color = Color.DarkRed;
                    line.Start = circle.Center;
                    line.End = circle.Corner;
                    line.Width = 1;

                    var grabberCenter = _packet.CreateScoped<IGizmoCube>();
                    grabberCenter.Box =
                        new OrientedBoundingBox(circle.Center + Vector3.Left, circle.Center + Vector3.Right);
                    grabberCenter.Color = Color.Red;

                    var grabberCorner = _packet.CreateScoped<IGizmoCube>();
                    grabberCorner.Box =
                        new OrientedBoundingBox(circle.Corner + Vector3.Left, circle.Corner + Vector3.Right);
                    grabberCorner.Color = Color.Red;

                    _provider.Gizmos.Add(line);
                    _provider.Gizmos.Add(grabberCenter);
                    _provider.Gizmos.Add(grabberCorner);
                    _gizmos[sketch] = [line, grabberCenter, grabberCorner];

                    break;
                }

                case IPolygon circle:
                {
                    var gizmos = _gizmos[sketch];

                    if (gizmos[0] is IGizmoLine gizmoLine)
                    {
                        gizmoLine.Start = circle.Center;
                        gizmoLine.End = circle.Segments >= 3 ? circle.Corner : circle.Center;
                    }

                    if (gizmos[1] is IGizmoCube gizmoCube)
                    {
                        gizmoCube.Box =
                            new OrientedBoundingBox(circle.Center - Vector3.One / 10.0f,
                                circle.Center + Vector3.One / 10.0f);
                    }

                    if (gizmos[2] is IGizmoCube gizmoCube1)
                    {
                        gizmoCube1.Box =
                            new OrientedBoundingBox(circle.Corner - Vector3.One / 10.0f,
                                circle.Corner + Vector3.One / 10.0f);
                    }

                    break;
                }
                case ISpline:
                    break;
            }
        }
    }

    private static Vector3 Snap(Vector3 point, Grid grid)
    {
        return new Vector3(
            grid.Offsets.X * MathF.Round(point.X / grid.Offsets.X),
            grid.Offsets.Y * MathF.Round(point.Y / grid.Offsets.Y),
            MathF.Round(point.Z));
    }

    private void CreatePolygon(SketchToolState state, Vector3 start, Vector3 end)
    {
        var polygon = _packet.CreateScoped<IPolygon>();
        polygon.Segments = _defaultSegments;
        polygon.Center = start;
        polygon.Corner = end;
        polygon.Depth = _defaultDepth;

        var node = _packet.CreateScoped<INode>();
        node.Name = PolygonNameGenerator.GenerateNodeName(_defaultSegments);

        state.ActiveSketch = (polygon, node);

        var sketchEntity = new Entity();
        sketchEntity.AddComponent(node);
        sketchEntity.AddComponent(polygon);

        _world.AddComponent(node);
        _world.AddComponent<ISketch>(polygon);

        _logger.Information("[Sketch Tool] Creating a {0}", node.Name);
    }
}
