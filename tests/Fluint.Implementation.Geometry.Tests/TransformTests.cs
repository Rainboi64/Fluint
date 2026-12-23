using System;
using System.Collections.Generic;
using Fluint.Editor.Base;
using Fluint.Editor.Base.Commands;
using Fluint.Editor.Base.Geometry;
using Fluint.Editor.Base.Transform;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class UndoStackTests
{
    private sealed class TrackingCommand : IUndoableEdit
    {
        public readonly List<string> Log = [];
        public void Execute() => Log.Add("execute");
        public void Undo()    => Log.Add("undo");
    }

    [Fact]
    public void Push_ExecutesCommand()
    {
        var stack = new UndoStack();
        var cmd   = new TrackingCommand();
        stack.Push(cmd);
        Assert.Contains("execute", cmd.Log);
    }

    [Fact]
    public void Undo_CallsCommandUndo()
    {
        var stack = new UndoStack();
        var cmd   = new TrackingCommand();
        stack.Push(cmd);
        stack.Undo();
        Assert.Contains("undo", cmd.Log);
    }

    [Fact]
    public void Redo_AfterUndo_ExecutesAgain()
    {
        var stack = new UndoStack();
        var cmd   = new TrackingCommand();
        stack.Push(cmd);
        stack.Undo();
        stack.Redo();
        Assert.Equal(2, cmd.Log.FindAll(s => s == "execute").Count);
    }

    [Fact]
    public void Undo_EmptyStack_DoesNotThrow()
    {
        var stack = new UndoStack();
        var ex    = Record.Exception(() => stack.Undo());
        Assert.Null(ex);
    }

    [Fact]
    public void Push_AfterUndo_ClearsRedoStack()
    {
        var stack = new UndoStack();
        var a     = new TrackingCommand();
        var b     = new TrackingCommand();
        stack.Push(a);
        stack.Undo();
        stack.Push(b);
        stack.Redo(); // nothing to redo; b is now the head
        Assert.Equal(1, b.Log.FindAll(s => s == "execute").Count);
    }
}

public class TransformCommandTests
{
    [Fact]
    public void Execute_RestoresAfterPositions()
    {
        var sys  = new GeometrySystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v    = mesh.AddVertex(Vector3.Zero);

        var before = new Dictionary<IVertex, Vector3> { [v] = Vector3.Zero };
        var after  = new Dictionary<IVertex, Vector3> { [v] = Vector3.UnitX };
        var cmd    = new TransformCommand(before, after, sys);

        cmd.Execute();

        Assert.Equal(Vector3.UnitX, v.Position);
    }

    [Fact]
    public void Undo_RestoresBeforePositions()
    {
        var sys  = new GeometrySystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v    = mesh.AddVertex(Vector3.UnitX);

        var before = new Dictionary<IVertex, Vector3> { [v] = Vector3.Zero };
        var after  = new Dictionary<IVertex, Vector3> { [v] = Vector3.UnitX };
        var cmd    = new TransformCommand(before, after, sys);

        cmd.Undo();

        Assert.Equal(Vector3.Zero, v.Position);
    }
}

public class TransformSessionTests
{
    private static (GeometrySystem sys, HalfEdgeMesh mesh, IVertex v) MakeScene()
    {
        var sys  = new GeometrySystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v = mesh.AddVertex(Vector3.Zero);
        v.Selected = true;
        sys.ActiveMesh = mesh;
        return (sys, mesh, v);
    }

    private static Matrix MakeViewProj()
    {
        var view = Matrix.LookAtRH(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY);
        var proj = Matrix.PerspectiveFovRH((float)(Math.PI / 3), 1f, 0.1f, 100f);
        return view * proj;
    }

    [Fact]
    public void Cancel_RestoresOriginalPositions()
    {
        var (sys, _, v) = MakeScene();
        var session = new TransformSession(TransformType.Translate, AxisConstraint.Free, sys, new UndoStack());
        session.Update(new Vector2(100, 0), MakeViewProj(), new Vector2(800, 600), Vector2.Zero);
        session.Cancel();
        Assert.Equal(Vector3.Zero, v.Position);
    }

    [Fact]
    public void Confirm_PushesCommandToUndoStack_AndCanBeUndone()
    {
        var (sys, _, v) = MakeScene();
        var undoStack = new UndoStack();
        var session   = new TransformSession(TransformType.Translate, AxisConstraint.Free, sys, undoStack);
        session.Update(new Vector2(100, 0), MakeViewProj(), new Vector2(800, 600), Vector2.Zero);
        session.Confirm();

        undoStack.Undo();

        Assert.Equal(Vector3.Zero, v.Position);
    }

    [Fact]
    public void NumericInput_OverridesMouseDelta_ForTranslate_X()
    {
        var (sys, _, v) = MakeScene();
        var session = new TransformSession(TransformType.Translate, AxisConstraint.X, sys, new UndoStack());
        session.AppendNumericInput('2');
        session.Update(Vector2.Zero, MakeViewProj(), new Vector2(800, 600), Vector2.Zero);
        Assert.Equal(2f, v.Position.X, precision: 3);
        Assert.Equal(0f, v.Position.Y, precision: 3);
    }
}
