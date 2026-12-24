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
    public void AStepInTheMiddleCanBeUndoneAlone()
    {
        using var level = new Level();
        var history = level.Session.History;
        level.Do(TwoBoxes);
        level.Do("""{"op": "translate", "objects": ["a", "b"], "by": [0, 5, 0]}""");
        var step = history.Undo[^1];
        level.Do("""{"op": "translate", "objects": ["a"], "by": [0, 1, 0]}""");

        var result = level.Host.Editor.Undo(level.Session, step);

        Assert.Single(result.Warnings); // a was moved again later.
        Assert.Equal((6f, 0f), (level.Info("a").Bounds!.Value.Min.Y, level.Info("b").Bounds!.Value.Min.Y));
        Assert.Equal(2, history.Undo.Count);
        Assert.Equal("nothing_to_undo", Assert.Throws<LevelEditException>(() => level.Host.Editor.Undo(level.Session, step)).Code);
        level.Host.Editor.Redo(level.Session);
        Assert.Equal(5f, level.Info("b").Bounds!.Value.Min.Y);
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
        Assert.Equal(["Did not undo the move of a: bob changed it after you."], result.Warnings);
        Assert.Equal(new Vector3(0, 1, 7), level.Info("a").Bounds!.Value.Min);
    }

    [Fact]
    public void UndoAndRedoSayWhatTheyLeftAloneAndBecauseOfWhom()
    {
        using var level = new Level();
        var (editor, bob) = (level.Host.Editor, level.Document.OpenSession("bob (4f2a)", LevelUserKind.Agent));
        var other = level.Document.OpenSession("eve", LevelUserKind.Agent);
        level.Do(TwoBoxes);

        // A resize changes the place and the shape. Bob's material is part of the shape only.
        level.Do("""{"op": "resize", "objects": ["a"], "min": [0,0,0], "max": [3,1,1]}""");
        level.Do("""{"op": "set_material", "objects": ["a"], "material": "red"}""", bob);
        level.Do("""{"op": "translate", "objects": ["b"], "by": [1,0,0]}""", other); // Has nothing to do with it.
        Assert.Equal(["Only partly undid the resize of a: bob changed it after you."], editor.Undo(level.Session).Warnings);

        level.Do("""{"op": "arrange", "objects": ["b"], "hidden": true}""");
        level.Do("""{"op": "delete", "objects": ["b"]}""", bob);
        Assert.Equal(["Did not undo \"arrange\" for b: bob deleted it after you."], editor.Undo(level.Session).Warnings);
        Assert.Equal(["Did not undo the creation of b: bob deleted it after you.", "Did not undo the creation of a: bob changed it after you."],
            editor.Undo(level.Session).Warnings);

        // Bob takes something back, which also changes it.
        level.Do("""{"op": "create_box", "name": "c", "min": [0,0,0], "max": [1,1,1]}""", bob);
        level.Do("""{"op": "translate", "objects": ["c"], "by": [0,5,0]}""", bob);
        level.Do("""{"op": "rotate", "objects": ["c"], "degrees": 90}""");
        editor.Undo(level.Session);
        editor.Undo(bob);
        Assert.Equal(["Did not redo the rotation of c: bob changed it after you."], editor.Redo(level.Session).Warnings);

        // Undoing a deletion makes the object again, and redoing it would delete Bob's work.
        level.Do("""{"op": "delete", "objects": ["c"]}""");
        editor.Undo(level.Session);
        level.Do("""{"op": "translate", "objects": ["c"], "by": [0,0,1]}""", bob);
        Assert.Equal(["Did not redo the deletion of c: bob changed it after you."], editor.Redo(level.Session).Warnings);

        // Nobody is known who did it any more.
        level.Do("""{"op": "translate", "objects": ["c"], "by": [0,0,1]}""");
        level.Do("""{"op": "translate", "objects": ["c"], "by": [0,0,1]}""", bob);
        level.Document.CloseSession(bob);
        Assert.Equal(["Did not undo the move of c: somebody else changed it after you."], editor.Undo(level.Session).Warnings);
    }

    [Fact]
    public void TheNewestStepCanBeReplaced_AndItsObjectsKeepTheirIdsAndNames()
    {
        using var level = new Level();
        var (editor, bob) = (level.Host.Editor, level.Document.OpenSession("bob", LevelUserKind.Agent));
        level.Do("""{"op": "create_box", "min": [9,0,0], "max": [10,1,1]}""", bob);
        level.Do("""{"op": "create_box", "min": [0,0,0], "max": [1,1,1]}""");
        var id = level.Info("box-2").Id;
        level.Do("""{"op": "delete", "objects": ["box-1"]}""", bob);

        Amend("""{"op": "create_box", "min": [0,0,0], "max": [1,4,1]}""");
        Assert.Equal(id, level.Info("box-2").Id); // Also the name stays, although box-1 is free now.
        Assert.Equal(4, level.Info("box-2").Bounds!.Value.Max.Y);

        // Another shape: the group stands for what was the box.
        var made = Amend("""{"op": "create_room", "min": [0,0,0], "max": [4,3,4]}""");
        Assert.Equal(id, level.Info("room-1").Id);
        Assert.Equal(6, made.Created.Count);
        var floor = level.Info("room-1.floor").Id;
        Amend("""{"op": "create_room", "min": [0,0,0], "max": [4,3,4], "open": ["down", "up"]}""");
        var north = level.Info("room-1.north").Id;
        Amend("""{"op": "create_room", "min": [0,0,0], "max": [5,3,4], "open": ["up"]}""");
        Assert.Equal(id, level.Info("room-1").Id);
        Assert.Equal(north, level.Info("room-1.north").Id);
        Assert.NotEqual(floor, level.Info("room-1.floor").Id);
        Assert.Equal(6, level.Document.Objects().Count);

        // All of it is one step, forwards and backwards.
        var end = level.State();
        Assert.Equal("create_room", Assert.Single(level.Session.History.Undo).Label);
        editor.Undo(level.Session);
        Assert.Contains("nothing_to_amend", editor.Amend(level.Session, """{"op": "create_box", "min": [0,0,0], "max": [1,1,1]}""").Error!.Code);
        editor.Redo(level.Session);
        Assert.Equal(end, level.State());
        editor.Undo(level.Session);
        Assert.Empty(level.Document.Objects());

        EditResult Amend(string json)
        {
            var result = editor.Amend(level.Session, json);
            Assert.True(result.Ok, result.Error?.Message);
            return result;
        }
    }

    [Fact]
    public void AStepThatCannotBeReplacedStaysAsItWas()
    {
        using var level = new Level();
        var (editor, bob) = (level.Host.Editor, level.Document.OpenSession("bob", LevelUserKind.Agent));
        level.Do("""{"op": "create_box", "name": "a", "min": [0,0,0], "max": [1,1,1]}""");
        var before = level.State();
        Assert.Equal("invalid_size", editor.Amend(level.Session, """{"op": "create_box", "min": [0,0,0], "max": [1,0,1]}""").Error!.Code);
        Assert.Equal(before, level.State());

        level.Do("""{"op": "translate", "objects": ["a"], "by": [0,5,0]}""", bob);
        before = level.State();
        var refused = editor.Amend(level.Session, """{"op": "create_box", "min": [0,0,0], "max": [2,1,1]}""");
        Assert.Equal("changed_since", refused.Error!.Code);
        Assert.Contains("bob changed it", refused.Error.Message);
        Assert.Equal(before, level.State());
        Assert.Single(level.Session.History.Undo);

        editor.Begin(level.Session, "work");
        Assert.Equal("transaction_open", editor.Amend(level.Session, """{"op": "create_box", "min": [0,0,0], "max": [2,1,1]}""").Error!.Code);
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
