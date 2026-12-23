//
// HistoryTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Undo, redo, transactions and several users.</summary>
public class HistoryTests
{
    private const string TwoBoxes = """[{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1]}, {"op": "create_box", "name": "b", "min": [2,0,0], "max": [3,1,1]}]""";

    [Fact]
    public void UndoAndRedoGoThroughTheExactSameStates()
    {
        using var level = new Level();
        var editor = level.Host.Editor;
        var states = new List<string> { level.State() };
        foreach (var json in new[]
                 {
                     TwoBoxes,
                     """{"op": "group", "objects": ["a", "b"], "name": "pair"}""",
                     """{"op": "rotate", "objects": ["pair"], "degrees": 33}""",
                     """{"op": "inset_faces", "object": "a", "faces": "all", "distance": 0.1}""",
                     """{"op": "clip", "objects": ["b"], "point": [2.5, 0.5, 0.5], "normal": [1, 2, 3]}""",
                     """{"op": "duplicate", "objects": ["pair"], "offset": [0, 3, 0], "count": 2}""",
                     """{"op": "delete", "objects": ["pair"]}"""
                 })
        {
            level.Do(json);
            states.Add(level.State());
        }

        Assert.Equal(states.Count - 1, level.Session.History.Undo.Count);
        for (var round = 0; round < 2; round++)
        {
            for (var i = states.Count - 2; i >= 0; i--)
            {
                Assert.True(editor.Undo(level.Session).Ok);
                Assert.Equal(states[i], level.State());
            }

            for (var i = 1; i < states.Count; i++)
            {
                Assert.True(editor.Redo(level.Session).Ok);
                Assert.Equal(states[i], level.State());
            }
        }

        Assert.Equal("nothing_to_redo", Assert.Throws<LevelEditException>(() => editor.Redo(level.Session)).Code);
    }

    [Fact]
    public void ANewEditEndsTheRedoList()
    {
        using var level = new Level();
        level.Do(TwoBoxes);
        level.Host.Editor.Undo(level.Session);
        level.Do(TwoBoxes);
        Assert.Throws<LevelEditException>(() => level.Host.Editor.Redo(level.Session));
        Assert.Equal(2, level.Document.Objects().Count);
    }

    [Fact]
    public void ABatchIsOneStepOrNothing()
    {
        using var level = new Level();
        level.Do(TwoBoxes);
        var before = level.State();
        var result = level.Host.Editor.ExecuteJson(level.Session, """
            [{"op": "translate", "objects": ["a"], "by": [5,0,0]}, {"op": "delete", "objects": ["b"]}, {"op": "delete", "objects": ["zebra"]}]
            """);
        Assert.False(result.Ok);
        Assert.Equal(2, result.FailedStep);
        Assert.Equal(before, level.State());
        Assert.Single(level.Session.History.Undo);

        level.Host.Editor.Undo(level.Session);
        Assert.Empty(level.Document.Objects());
    }

    [Fact]
    public void EachUserUndoesOnlyTheirOwnEdits()
    {
        using var level = new Level();
        var editor = level.Host.Editor;
        var (ann, bob) = (level.Session, level.Document.OpenSession("bob", LevelUserKind.Agent));
        level.Do(TwoBoxes, ann);
        level.Do("""{"op": "translate", "objects": ["a"], "by": [0, 1, 0]}""", ann);
        level.Do("""{"op": "translate", "objects": ["b"], "by": [0, 2, 0]}""", bob);
        level.Do("""{"op": "set_material", "objects": ["a"], "material": "red"}""", bob);
        level.Do("""{"op": "translate", "objects": ["b"], "by": [0, 0, 4]}""", ann);

        editor.Undo(ann); // b back north, but Bob's 2 m up stay.
        Assert.Equal(new Vector3(2, 2, 0), level.Info("b").Bounds!.Value.Min);
        editor.Undo(ann); // a down again; Bob's material stays.
        Assert.Equal(new Vector3(0, 0, 0), level.Info("a").Bounds!.Value.Min);
        Assert.Equal(["red"], level.Info("a").Materials);

        editor.Undo(bob);
        Assert.NotEqual(["red"], level.Info("a").Materials!);
        editor.Undo(bob);
        Assert.Equal(new Vector3(2, 0, 0), level.Info("b").Bounds!.Value.Min);
        Assert.Throws<LevelEditException>(() => editor.Undo(bob));

        editor.Redo(ann);
        Assert.Equal(new Vector3(0, 1, 0), level.Info("a").Bounds!.Value.Min);

        // Ann's second step was made when Bob's was in place. He has taken his back, so hers no longer fits.
        Assert.NotEmpty(editor.Redo(ann).Warnings);
        Assert.Equal(new Vector3(2, 0, 0), level.Info("b").Bounds!.Value.Min);
    }

    [Fact]
    public void UndoKeepsWhatSomebodyElseChangedSince()
    {
        using var level = new Level();
        var bob = level.Document.OpenSession("bob", LevelUserKind.Agent);
        level.Do(TwoBoxes);
        level.Do("""{"op": "translate", "objects": ["a"], "by": [0, 1, 0]}""");
        level.Do("""{"op": "translate", "objects": ["a"], "by": [0, 0, 7]}""", bob);

        var result = level.Host.Editor.Undo(level.Session);
        Assert.NotEmpty(result.Warnings);
        Assert.Equal(new Vector3(0, 1, 7), level.Info("a").Bounds!.Value.Min);
    }

    [Fact]
    public void UndoingADeletionBringsEverythingBackUnderTheSameId()
    {
        using var level = new Level();
        level.Do("""{"op": "create_room", "name": "room", "min": [0,0,0], "max": [4,3,4]}""");
        var id = level.Info("room.floor").Id;
        level.Do("""{"op": "delete", "objects": ["room"]}""");
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(id, level.Info("room.floor").Id);
        Assert.Equal(6, level.Info("room").Members!.Count);
    }

    [Fact]
    public void ATransactionIsOneStep()
    {
        using var level = new Level();
        var editor = level.Host.Editor;
        level.Do(TwoBoxes);
        var before = level.State();
        editor.Begin(level.Session, "drag");
        for (var i = 0; i < 5; i++)
        {
            Assert.True(level.Do("""{"op": "translate", "objects": ["a"], "by": [1, 0, 0]}""").InTransaction);
        }

        Assert.Throws<LevelEditException>(() => editor.Undo(level.Session));
        Assert.Throws<LevelEditException>(() => editor.Begin(level.Session, "another"));
        editor.Commit(level.Session);
        Assert.Equal(5, level.Info("a").Bounds!.Value.Min.X);
        Assert.Equal("drag", level.Session.History.Undo[^1].Label);
        editor.Undo(level.Session);
        Assert.Equal(before, level.State());
    }

    [Fact]
    public void RollingBackLeavesNoTrace()
    {
        using var level = new Level();
        var editor = level.Host.Editor;
        level.Do(TwoBoxes);
        var before = level.State();
        editor.Begin(level.Session, "experiment");
        level.Do("""{"op": "delete", "objects": ["a"]}""");
        level.Do("""{"op": "extrude_faces", "object": "b", "faces": "up", "distance": 2}""");
        level.Do("""{"op": "create_box", "name": "a", "min": [7,7,7], "max": [8,8,8]}""");
        editor.Rollback(level.Session);
        Assert.Equal(before, level.State());
        Assert.Single(level.Session.History.Undo);
        Assert.Throws<LevelEditException>(() => editor.Commit(level.Session));
    }

    [Fact]
    public void ADragStartsFromTheOriginalStateOnEveryMove()
    {
        using var level = new Level();
        var editor = level.Host.Editor;
        level.Do(TwoBoxes);
        editor.Begin(level.Session, "Extrude");
        foreach (var distance in new[] { 0.5f, 1, 3, 2 })
        {
            editor.Rollback(level.Session, true);
            Assert.True(editor.Execute(level.Session, new ExtrudeFacesRequest { Object = "a", Faces = FaceSelector.Of(LevelDirection.Up), Distance = distance }).Ok);
        }

        editor.Commit(level.Session);
        Assert.Equal(3, level.Check("a").Volume!.Value, 4);
        Assert.Equal(10, level.Solid("a").Faces.Length); // One extrusion, not four.
        editor.Undo(level.Session);
        Assert.Equal(6, level.Solid("a").Faces.Length);
    }

    [Fact]
    public void AFailedEditInsideATransactionKeepsTheEarlierOnes()
    {
        using var level = new Level();
        level.Host.Editor.Begin(level.Session, "work");
        level.Do(TwoBoxes);
        level.Fail("""[{"op": "delete", "objects": ["a"]}, {"op": "delete", "objects": ["zebra"]}]""");
        level.Host.Editor.Commit(level.Session);
        Assert.Equal(2, level.Document.Objects().Count);
    }

    [Fact]
    public void AnEditWithoutEffectIsNoStep()
    {
        using var level = new Level();
        level.Do(TwoBoxes);
        level.Do("""{"op": "translate", "objects": ["a"], "by": [0, 0, 0]}""");
        Assert.Single(level.Session.History.Undo);
    }

    [Fact]
    public void SelectionGridAndCamerasBelongToTheUserAndAreNotUndone()
    {
        using var level = new Level();
        var bob = level.Document.OpenSession("bob");
        level.Do(TwoBoxes);
        level.Session.Selection = LevelSelection.Of(level.Info("a").Id);
        var revision = level.Document.Revision;
        bob.Grid = new LevelGrid(1, true);
        bob.Cameras["top"] = new LevelCamera(new Vector3(0, 10, 0), Vector3.Zero, 0.01f);
        Assert.Empty(bob.Selection.Objects);
        Assert.NotEqual(bob.Grid, level.Session.Grid);
        Assert.Equal(revision, level.Document.Revision);
        level.Host.Editor.Undo(level.Session);
        Assert.Empty(level.Session.SelectedObjects()); // The object is gone; the selection does not break.
    }
}
