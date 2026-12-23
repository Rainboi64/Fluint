using System;
using System.Collections.Generic;
using System.Reflection;
using Fluint.Editor.Base;
using Fluint.Editor.Base.Geometry;
using Fluint.Input.Base;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Gizmos;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Windowing;

namespace Fluint.Implementation.Geometry.Tests.Support;

/// <summary>
///     The services the editor tools ask the module container for, without the rest of the application.
///     This is the only place in the tests that knows how <see cref="ModulePacket" /> is put together.
/// </summary>
public sealed class TestModules
{
    public TestModules()
    {
        Packet = new ModulePacket(null, [], [], []);

        Packet.SingletonMappings[typeof(ILogger)] = DispatchProxy.Create<ILogger, SilentLogger>();
        Packet.SingletonMappings[typeof(IConfigurationManager)] = new EmptyConfiguration();
        Packet.SingletonMappings[typeof(IGeometrySystem)] = Geometry;
        Packet.SingletonMappings[typeof(IEditorModeManager)] = Modes;
        Packet.SingletonMappings[typeof(IUndoStack)] = Undo;
        Packet.SingletonMappings[typeof(IGizmoProvider)] = Gizmos;

        Packet.ScopedMappings[typeof(IMouseCapture)] = typeof(StillMouseCapture);
        Packet.ScopedMappings[typeof(IGizmoCube)] = typeof(PlainGizmoCube);
    }

    public ModulePacket Packet
    {
        get;
    }

    public GeometrySystem Geometry
    {
        get;
    } = new();

    public EditorModeManager Modes
    {
        get;
    } = new();

    public CountingUndoStack Undo
    {
        get;
    } = new();

    public GizmoList Gizmos
    {
        get;
    } = new();

    /// <summary>The real bindings manager with its default bindings (nothing saved in configuration).</summary>
    public BindingsManager CreateBindings()
    {
        return new BindingsManager(Packet);
    }

    // Accepts every ILogger call and does nothing.
    public class SilentLogger : DispatchProxy
    {
        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            return null;
        }
    }

    public sealed class EmptyConfiguration : IConfigurationManager
    {
        public T Get<T>() where T : IConfiguration => throw new InvalidOperationException("Nothing is configured.");

        public void Add(IConfiguration configuration)
        {
        }

        public void Save()
        {
        }

        public bool Contains<T>() where T : IConfiguration => false;
    }

    public sealed class GizmoList : IGizmoProvider
    {
        public List<IGizmo> Gizmos
        {
            get;
        } = [];
    }

    /// <summary>A real undo stack that also counts how often undo and redo were asked for.</summary>
    public sealed class CountingUndoStack : IUndoStack
    {
        private readonly UndoStack _inner = new();

        public int Pushes
        {
            get;
            private set;
        }

        public int Undos
        {
            get;
            private set;
        }

        public int Redos
        {
            get;
            private set;
        }

        public void Push(ICommand command)
        {
            Pushes++;
            _inner.Push(command);
        }

        public void Undo()
        {
            Undos++;
            _inner.Undo();
        }

        public void Redo()
        {
            Redos++;
            _inner.Redo();
        }

        public void Clear()
        {
            _inner.Clear();
        }
    }

    public sealed class PlainGizmoCube : IGizmoCube
    {
        public OrientedBoundingBox Box
        {
            get;
            set;
        }

        public Color Color
        {
            get;
            set;
        }

        public PositionWidthColorVertex[] GetVertices() => [];
    }

    public sealed class StillMouseCapture : IMouseCapture
    {
        public int X => 0;
        public int Y => 0;

        public void Begin(IWindow window)
        {
        }

        public void Capture()
        {
        }

        public void Update()
        {
        }
    }
}
