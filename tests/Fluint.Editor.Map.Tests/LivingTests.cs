//
// LivingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Text.Json;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>Things that grow, as a person at the screen meets them.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public class LivingTests(ITestOutputHelper output)
{
    private string? _last;

    private static byte[] Tree => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow"));

    private static MapDriver Planted(string settings)
    {
        var map = new MapDriver();
        map.Host.Project.Write("flows/tree.flow", Tree);
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, $$"""{"op":"grow","flow":"tree","name":"oak","position":[0,0,0],"settings":{{settings}}}""").Ok);
        Until(map, () => map.Document.Growths.Of(map.Document.IdOf(map.Document.FindByName("oak")[0])).Progress == 1);
        return map;
    }

    private static void Until(MapDriver map, Func<bool> isSo)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            map.Frame();
            Assert.True(clock.Elapsed.TotalSeconds < 20);
            Thread.Sleep(1);
        } while (!isSo());

        map.Frame();
    }

    [Fact]
    public void AClickSelectsTheTree_AndWithAltOnePiece()
    {
        using var map = Planted("{\"levels\":0}");
        var on = new Vector3(0, 0.5f, 0); // On the trunk, in the front view.
        map.Click(LevelView.Front, on);
        Assert.Equal(["oak"], map.Selected());
        Assert.Null(map.Map.Piece);
        map.Click(LevelView.Left, on, Key.LeftAlt);
        Assert.Equal(["oak"], map.Selected());
        Assert.Equal("trunk", map.Map.Piece!.Value.Name);

        // Once it is an object of its own, Alt selects it, and without Alt it is still the tree.
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op":"change_piece","object":"oak","pieces":["trunk"],"material":"gold"}""").Ok);
        map.Frame(60);
        map.Click(LevelView.Front, on, Key.LeftAlt);
        Assert.Equal(["oak.trunk"], map.Selected());
        Assert.Null(map.Map.ChosenPiece); // It is what is selected.
        map.Frame(60);
        map.Click(LevelView.Left, on);
        Assert.Equal(["oak"], map.Selected());
    }

    [Fact]
    public void ADoubleClickGoesInsideOfTheTree_WhereEachClickPicksAPiece()
    {
        using var map = Planted("{\"levels\":1}");
        var on = new Vector3(0, 0.5f, 0);
        Quickly(on);
        Assert.Equal(["oak"], map.Selected());
        Assert.Equal(("oak", "trunk"), (map.Map.Inside.Current!.Name, map.Map.Piece!.Value.Name));

        // Another piece with one click: any point where one is drawn and the trunk is not.
        var item = map.Map.Scene.Find(map.Session.Inside)!;
        var branch = item.Parts.First(part => part.Name.StartsWith("trunk/branch", StringComparison.Ordinal)).First;
        map.Frame(60);
        map.Click(LevelView.Front, (item.Points[branch + 6] + item.Points[branch + 7]) / 2);
        Assert.StartsWith("trunk/branch", map.Map.Piece!.Value.Name);
        Assert.Equal(["oak"], map.Selected());

        // Out again, and what was picked is still picked. Then a click is the whole tree.
        map.Press(Key.Escape);
        Assert.False(map.Map.Inside.IsOn);
        Assert.StartsWith("trunk/branch", map.Map.Piece!.Value.Name);
        map.Frame(60);
        map.Click(LevelView.Front, on);
        Assert.Null(map.Map.Piece);

        void Quickly(Vector3 at)
        {
            map.MoveTo(LevelView.Front, at);
            for (var i = 0; i < 2; i++)
            {
                map.Input.Press(MouseButton.Left);
                map.Frame(2);
                map.Input.Release(MouseButton.Left);
                map.Frame(2);
            }
        }
    }

    [Fact]
    public void AFlowDraggedFromTheFilesGrows_AndDetailsChangesIt()
    {
        using var lab = new WindowLab();
        lab.Project.Write("flows/tree.flow", Tree);
        Until(() => Ask(lab, "panel-press", new { panel = "map.files", control = "folder.flows" }).Status == CommandStatus.Success);
        Until(() => Ask(lab, "panel-drop", new { panel = "map.files", control = "file.flows/tree.flow", to_panel = "map.view:top", to_control = "view" }).Status == CommandStatus.Success);
        var document = lab.Map.Document;
        var tree = Assert.Single(document.Objects(), entity => document.KindOf(entity) == LevelObjectKind.Living);
        var id = document.IdOf(tree);
        Until(() => document.Growths.Of(id).Progress == 1);
        lab.Map.Session.Selection = LevelSelection.Of(id);
        lab.Frame(4);
        Assert.Contains("Has grown from flows/tree.flow", Read());
        Assert.Contains("283 pieces", Read());

        var before = document.Growths.Of(id).Pieces;
        Press("new_seed");
        Until(() => document.Growths.Of(id).Pieces != before);
        Set($"setting.{id}.branches", "2");
        Set($"setting.{id}.leaf", "gold");
        Until(() => document.Growths.Of(id) is { Progress: 1 } growth && growth.Pieces.Length == 1 + 2 + 4 + 8 + 16 + 32 && growth.Pieces.Any(piece => piece.Material == "gold"));
        Assert.Equal(["grow", "set_growth", "set_growth", "set_growth"], lab.Map.Session.History.Undo.Select(step => step.Label));

        lab.Map.Piece = (id, "trunk/branch 1");
        lab.Frame(2);
        Press("change_piece");
        lab.Frame(2);
        var changed = Assert.Single(lab.Map.Session.SelectedObjects());
        Assert.Contains("trunk.branch 1", document.NameOf(changed));
        Assert.Contains("changed by hand", Read());
        Press("bring_back");
        Assert.Empty(document.MembersOf(tree));

        lab.Map.Session.Selection = LevelSelection.Of(id);
        lab.Frame(2);
        Press("make_plain");
        Assert.Equal(LevelObjectKind.Group, document.KindOf(tree));
        Assert.Equal(63, document.MembersOf(tree).Count);
        return;

        string Read()
        {
            return JsonSerializer.Serialize(Ask(lab, "panel-read", new { panel = "map.details" }).Data).Replace("\\u0022", "'");
        }

        void Press(string control)
        {
            var answer = Ask(lab, "panel-press", new { panel = "map.details", control });
            Assert.True(answer.Status == CommandStatus.Success, answer.Message);
            lab.Frame(2);
        }

        void Set(string control, string value)
        {
            var answer = Ask(lab, "panel-set", new { panel = "map.details", control, value });
            Assert.True(answer.Status == CommandStatus.Success, answer.Message + Read());
            lab.Frame(2);
        }

        void Until(Func<bool> isSo)
        {
            var clock = Stopwatch.StartNew();
            while (!isSo())
            {
                Assert.True(clock.Elapsed.TotalSeconds < 20, _last);
                Thread.Sleep(5);
                lab.Frame();
            }

            lab.Frame(2);
        }

        CommandResult Ask(WindowLab lab, string command, object arguments)
        {
            var answer = lab.Ask(command, arguments);
            _last = answer.Message; // For a test that waits in vain.
            return answer;
        }
    }

    [Fact]
    public void AltOnAChangedBranchChoosesAPieceOnIt()
    {
        using var map = Planted("{\"levels\":2}");
        Do("""{"op":"change_piece","object":"oak","pieces":["trunk/branch 1"]}""");
        var branch = map.Document.FindByName("oak.trunk.branch 1")[0];
        var (id, tree) = (map.Document.IdOf(branch), map.Document.IdOf(map.Document.FindByName("oak")[0]));
        map.Session.Selection = LevelSelection.Of(id);
        map.Map.Piece = (id, "trunk/branch 1/leaves 1");
        Assert.Null(map.Map.ChosenPiece); // No such piece with two levels: leaves are on the second. It is on the branch itself.
        map.Map.Piece = (id, "trunk/branch 1/branch 2");
        Assert.Equal((tree, new PieceName("trunk/branch 1/branch 2")), map.Map.ChosenPiece);
        var item = map.Map.Scene.Find(id)!;
        Assert.Equal(new PieceName("trunk/branch 1"), item.Piece);
        Assert.Equal(1 + 3 + 6, item.Parts.Count);
        Assert.Equal("trunk/branch 1/branch 2", item.PieceAt(item.Parts.ToList().FindIndex(part => part.Name == "trunk/branch 1/branch 2")));

        void Do(string json)
        {
            Assert.True(map.Host.Editor.ExecuteJson(map.Session, json).Ok);
            map.Frame();
        }
    }

    [Fact]
    public void ASelectedTreeKeepsItsColours_AndAChosenPieceAndWhatIsOnItLightUp()
    {
        using var map = Planted("{\"levels\":2}");
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op":"create_box","name":"box","min":[20,0,0],"max":[21,1,1]}""").Ok);
        map.Frame();
        var (tree, box) = (map.Document.IdOf(map.Document.FindByName("oak")[0]), map.Document.IdOf(map.Document.FindByName("box")[0]));
        Assert.Equal((0, 0), Lit([], null));
        Assert.Equal((12, 0), Lit([box], null)); // A block is tinted as before.
        Assert.Equal((0, 0), Lit([tree], null));
        Assert.Equal((12, 12 * 9), Lit([tree], (tree, new PieceName("trunk/branch 1")))); // Itself, and three branches with two leaves each.
        Assert.Equal((12, 0), Lit([tree], (tree, new PieceName("trunk/branch 1/branch 1/leaves 1"))));

        // The same when it is an object of its own.
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op":"change_piece","object":"oak","pieces":["trunk/branch 1","trunk/branch 1/branch 2"],"material":"gold"}""").Ok);
        map.Frame();
        Assert.Equal((12, 12 * 9), Lit([map.Document.IdOf(map.Document.FindByName("oak.trunk.branch 1")[0])], null));
        Assert.Equal((0, 0), Lit([tree], null));

        // Triangles in the strong and in the weak tint of the selection.
        (int Strong, int Weak) Lit(StableId[] selected, (StableId, PieceName)? piece)
        {
            var graphics = new ThemeTests.FakeGraphics();
            using var renderer = new MapRenderer(graphics.Factory, map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
            renderer.Update(map.Map.Scene, new Palette(new ThemeValues()), selected, [], StableId.None, null, piece);
            var tinted = graphics.Faces().Concat(renderer.Marks.All.SelectMany(thing => Enumerable.Repeat(thing.Color, (thing.Shape.Boxes.Length * 12 + thing.Shape.Triangles.Length) * 3)))
                .Where(color => color.W is > 0 and < 1).ToList();
            var weak = tinted.Count(color => color.W < 0.12f);
            return ((tinted.Count - weak) / 3, weak / 3);
        }
    }

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void ALargeTreeIsPutIntoTheViewsWithoutALongFrame(int levels)
    {
        using var map = Planted("{\"levels\":2}");
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, $$"""{"op":"set_growth","objects":["oak"],"settings":{"levels":{{levels}} } }""").Ok);
        var id = map.Document.IdOf(map.Document.FindByName("oak")[0]);
        var (longest, clock) = (0.0, Stopwatch.StartNew());
        while (map.Map.Scene.Find(id)!.Points.Length != 8 * map.Document.Growths.Of(id).Pieces.Length || map.Document.Growths.Of(id).Progress < 1)
        {
            var start = Stopwatch.GetTimestamp();
            map.Frame();
            longest = Math.Max(longest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Thread.Sleep(1);
        }

        output.WriteLine($"{map.Document.Growths.Of(id).Pieces.Length} pieces after {clock.ElapsedMilliseconds} ms, longest frame {longest:0.0} ms");
        Assert.True(longest < 150, $"{longest} ms");
    }
}
