//
// EditorShowings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;

namespace Fluint.Showings;

/// <summary>What people ask who draw a level. Every one of them is played from beginning to end by a test.</summary>
public sealed class EditorShowings(ILocalizationManager? texts = null) : IShowingSource
{
    private const string Wall = """
                                [{"op":"create_box","name":"floor","min":[-3,-0.25,-2],"max":[3,0,2],"material":"oak"},
                                 {"op":"create_box","name":"wall","min":[-2.5,0,-0.25],"max":[2.5,3,0],"material":"plaster"}]
                                """;

    private const string Table = """{"op":"create_box","name":"table","min":[-1,0,-1],"max":[1,1,1],"material":"oak"}""";

    private const string Ground = """{"op":"create_box","name":"ground","min":[-2.5,-0.25,-2],"max":[2.5,0,2],"material":"grass"}""";

    private const string Post = """
                                [{"op":"create_box","name":"ground","min":[-3,-0.25,-1],"max":[3,0,1],"material":"grass"},
                                 {"op":"create_box","name":"post","min":[-2.125,0,-0.125],"max":[-1.875,1.5,0.125],"material":"oak"}]
                                """;

    private const string Stool = """
                                 [{"op":"create_box","name":"ground","min":[-3,-0.25,-3],"max":[3,0,3],"material":"grass"},
                                  {"op":"create_box","name":"stool","min":[1.75,0,-0.25],"max":[2.25,0.5,0.25],"material":"oak"}]
                                 """;

    private const string Wing = """
                                [{"op":"create_box","name":"ground","min":[-3,-0.25,-1],"max":[3,0,1.5],"material":"concrete"},
                                 {"op":"create_prism","name":"wing","points":[[0.5,0,0.5],[2.5,0,0.5],[0.5,2,0.5]],"by":[0,0,-0.5],"material":"brick"}]
                                """;

    private const string Two = """
                               [{"op":"create_box","name":"low","min":[-1.5,0,-0.75],"max":[0.75,1,0.75],"material":"brick"},
                                {"op":"create_box","name":"high","min":[0.5,0,-0.5],"max":[1.5,2,0.5],"material":"brick"}]
                               """;

    private const string Block = """{"op":"create_box","name":"block","min":[-1,0,-0.75],"max":[1,1,0.75],"material":"brick"}""";

    private const string Apart = """
                                 [{"op":"create_box","name":"first","min":[-2,0,1],"max":[-1,1,2],"material":"brick"},
                                  {"op":"create_box","name":"second","min":[1,0,0],"max":[2,1,1],"material":"plaster"}]
                                 """;

    private const string House = """{"op":"create_box","name":"house","min":[-1.5,0,-1],"max":[1.5,2,1],"material":"plaster"}""";

    private const string Tree = """
                                [{"op":"create_box","name":"trunk","min":[-0.125,0,-0.125],"max":[0.125,1,0.125],"material":"oak"},
                                 {"op":"create_box","name":"crown","min":[-0.5,1,-0.5],"max":[0.5,2,0.5],"material":"grass"},
                                 {"op":"group","objects":["trunk","crown"],"name":"tree"}]
                                """;

    private const string Room = """
                                [{"op":"create_room","name":"room","min":[-2.5,0,-2],"max":[2.5,3,2],"material":"plaster"},
                                 {"op":"create_box","name":"table","min":[-0.75,0.25,-0.5],"max":[0.75,1,0.5],"material":"oak"}]
                                """;

    private const string Pillars = """
                                   [{"op":"create_box","name":"floor","min":[-3,-0.25,-1.5],"max":[3,0,1.5],"material":"concrete"},
                                    {"op":"create_box","name":"pillar-1","min":[-2.5,0,-0.25],"max":[-2,2,0.25]},
                                    {"op":"create_box","name":"pillar-2","min":[-0.25,0,-0.25],"max":[0.25,2,0.25]},
                                    {"op":"create_box","name":"pillar-3","min":[2,0,-0.25],"max":[2.5,2,0.25]},
                                    {"op":"create_box","name":"chest","min":[0.75,0,0.5],"max":[1.5,0.5,1]}]
                                   """;

    public IReadOnlyList<Showing> Showings =>
    [
        new("map.door", Text("door", "Cut a door into a wall"), Text("door.answer", "Draw it on the wall with the block tool and push it in. At the far side it goes right through."),
        [
            new ShowingStep(Text("door.1", "Take the block tool.")) { At = new Vector3(-0.5f, 2.25f, 0), Does = "create_box" },
            new ShowingStep(Text("door.2", "Draw the door on the wall.")) { At = new Vector3(-0.5f, 2.25f, 0), Hand = ShowingHand.Drag, To = new Vector3(0.5f, 0, 0) },
            new ShowingStep(Text("door.3", "A minus goes in, and 1 is deeper than the wall is thick: right through.")) { Types = "-1" },
            new ShowingStep(Text("door.4", "Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("door.words", "hole opening window doorway gap carve subtract"),
            Stage = new ShowingStage(Wall) { From = new Vector3(0.5f, 0.35f, 1) },
            Begins = "map.tool.block", Then = Text("door.then", "Draw the door on your wall. Then push it in, or type how far with a minus, and press Enter.")
        },
        new("map.round", Text("round", "Round the edges of a block"), Text("round.answer", "Select it and choose Round. The further the mouse goes, the rounder it gets. A number is the radius."),
        [
            new ShowingStep(Text("round.1", "Select the block.")) { At = new Vector3(0, 1, 0), Hand = ShowingHand.Click },
            new ShowingStep(Text("round.2", "Round is behind Cut.")) { Does = "map.edit.round" },
            new ShowingStep(Text("round.3", "Move, or type the radius.")) { Types = "0.15" },
            new ShowingStep(Text("round.4", "Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("round.words", "round soft bevel chamfer smooth fillet corner corners rounded edge"),
            Stage = new ShowingStage(Table),
            Begins = "map.edit.round", Then = Text("round.then", "Move the mouse, or type the radius. Enter keeps it.")
        },
        new("map.row", Text("row", "Repeat something along a line"), Text("row.answer", "Select it and choose Repeat. The mouse says how far apart and in which direction, and the wheel how many."),
        [
            new ShowingStep(Text("row.1", "Select what you want several times.")) { At = new Vector3(-2, 1, 0.125f), Hand = ShowingHand.Click },
            new ShowingStep(Text("row.2", "Repeat is behind the copy.")) { Does = "repeat" },
            new ShowingStep(Text("row.3", "Move to say where the next one is.")) { At = new Vector3(-2, 0, 0.1f), Hand = ShowingHand.Move, To = new Vector3(-1, 0, 0.1f) },
            new ShowingStep(Text("row.4", "Say how many there are.")) { Does = "count.5" },
            new ShowingStep(Text("row.5", "Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("row.words", "array row copies many several times fence pattern duplicate next line multiple"),
            Stage = new ShowingStage(Post) { Room = 0.0f },
            Begins = "repeat", Then = Text("row.then", "The mouse says how far apart. How many is on the wheel, and Enter keeps it.")
        },
        new("map.circle", Text("circle", "Repeat something in a circle"), Text("circle.answer", "Choose Repeat, then Around. The mouse says where the middle is, and a number how many there are."),
        [
            new ShowingStep(Text("circle.1", "Select what you want several times.")) { At = new Vector3(2, 0.5f, 0), Hand = ShowingHand.Click },
            new ShowingStep(Text("circle.2", "Repeat is behind the copy.")) { Does = "repeat" },
            new ShowingStep(Text("circle.3", "Not in a row, but around.")) { Does = "repeat.around" },
            new ShowingStep(Text("circle.4", "Point to the middle.")) { At = new Vector3(1.2f, 0, 0), Hand = ShowingHand.Move, To = new Vector3(0, 0, 0) },
            new ShowingStep(Text("circle.5", "Type how many.")) { Types = "8" },
            new ShowingStep(Text("circle.6", "Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("circle.words", "array around circular ring radial round table chairs copies many pattern"),
            Stage = new ShowingStage(Stool) { From = new Vector3(0.4f, 0.9f, 1) },
            Begins = "repeat", Then = Text("circle.then", "M goes on to Around. Point to the middle, type how many, and press Enter.")
        },
        new("map.mirror", Text("mirror", "Mirror something"), Text("mirror.answer", "Select it and choose Mirror. The mouse says where the mirror stands. What you change later on one side changes on the other too."),
        [
            new ShowingStep(Text("mirror.1", "Select it.")) { At = new Vector3(1.5f, 0.5f, 0.5f), Hand = ShowingHand.Click },
            new ShowingStep(Text("mirror.2", "Mirror is behind the copy.")) { Does = "mirror" },
            new ShowingStep(Text("mirror.3", "Point to where the mirror stands.")) { At = new Vector3(1, 0, 0.5f), Hand = ShowingHand.Move, To = new Vector3(0, 0, 0.5f) },
            new ShowingStep(Text("mirror.4", "Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("mirror.words", "flip reflect symmetric symmetry other side opposite"),
            Stage = new ShowingStage(Wing) { Room = 0.1f },
            Begins = "mirror", Then = Text("mirror.then", "Point to where the mirror stands. Enter keeps it.")
        },
        new("map.combine", Text("combine", "Make one block out of several"), Text("combine.answer", "Select them and choose Combine. Scrolling goes from joining to what they share, and to one without the other."),
        [
            new ShowingStep(Text("combine.1", "Select one block.")) { At = new Vector3(-0.8f, 1, 0.6f), Hand = ShowingHand.Click },
            new ShowingStep(Text("combine.2", "Shift and a click add the other.")) { At = new Vector3(1.2f, 1.5f, 0.6f), Hand = ShowingHand.Click, Adds = true },
            new ShowingStep(Text("combine.3", "Combine is behind Cut.")) { Does = "map.tool.combine" },
            new ShowingStep(Text("combine.4", "They are one already. Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("combine.words", "join merge union unite weld boolean intersect subtract glue together combine blocks"),
            Stage = new ShowingStage(Two),
            Begins = "map.tool.combine", Then = Text("combine.then", "Scroll for another way to combine them. Enter keeps it.")
        },
        new("map.pull", Text("pull", "Pull a face out of a block"), Text("pull.answer", "Go into Edit mode, pick the face and choose Pull out. A number says how far, and a minus pushes it in."),
        [
            new ShowingStep(Text("pull.1", "Select the block.")) { At = new Vector3(0, 1, 0), Hand = ShowingHand.Click },
            new ShowingStep(Text("pull.2", "Edit works inside of it.")) { Does = "map.edit_mode" },
            new ShowingStep(Text("pull.3", "Work with faces.")) { Does = "map.edit.faces" },
            new ShowingStep(Text("pull.4", "Pick the one you want.")) { At = new Vector3(1, 0.5f, 0), Hand = ShowingHand.Click },
            new ShowingStep(Text("pull.5", "Pull it out.")) { Does = "map.edit.extrude" },
            new ShowingStep(Text("pull.6", "Type how far.")) { Types = "1.5" },
            new ShowingStep(Text("pull.7", "Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("pull.words", "extrude push extend longer side stretch faces wing"),
            Stage = new ShowingStage(Block) { Room = 0.35f }
        },
        new("map.size", Text("size", "Give something an exact size"), Text("size.answer", "Type the number while you make it or change it. For a block that is there already, the panel Details has its width, height and depth."),
        [
            new ShowingStep(Text("size.1", "Take the block tool.")) { At = new Vector3(-1, 0, -1), Does = "create_box" },
            new ShowingStep(Text("size.2", "Draw what it stands on.")) { At = new Vector3(-1, 0, -1), Hand = ShowingHand.Drag, To = new Vector3(1, 0, 0.5f) },
            new ShowingStep(Text("size.3", "Type the height.")) { Types = "2.35" },
            new ShowingStep(Text("size.4", "Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("size.words", "precise measure dimensions metres number type width height length exactly centimetres"),
            Stage = new ShowingStage(Ground) { Room = 0.05f },
            Begins = "panel.map.details", Then = Text("size.then", "Width, height and depth are in Details. Type what they should be.")
        },
        new("map.line_up", Text("line_up", "Line two things up"), Text("line_up.answer", "Move one near a corner, an edge or the middle of the other. The mouse catches it, and a small word says what it caught."),
        [
            new ShowingStep(Text("line_up.1", "Select the one to move.")) { At = new Vector3(-1.5f, 0, 1.5f), Hand = ShowingHand.Click },
            new ShowingStep(Text("line_up.2", "Take it at a corner, and move it.")) { At = new Vector3(-1, 0, 2), Does = "map.move" },
            new ShowingStep(Text("line_up.3", "Go near the corner of the other one.")) { At = new Vector3(-1, 0, 2), Hand = ShowingHand.Move, To = new Vector3(1, 0, 1) },
            new ShowingStep(Text("line_up.4", "Corner on corner. Enter keeps it.")) { Does = "done" }
        ])
        {
            OtherWords = Text("line_up.words", "align snap corner exactly beside flush edge together position"),
            Stage = new ShowingStage(Apart) { From = new Vector3(0.3f, 1, 1) },
            Begins = "map.move", Then = Text("line_up.then", "Go near a corner or an edge of the other one. Enter keeps it.")
        },
        new("map.material", Text("material", "Put a material on something"), Text("material.answer", "Select it and choose Material. The first ones are on the wheel, and all of them are in the list."),
        [
            new ShowingStep(Text("material.1", "Select it.")) { At = new Vector3(0.5f, 1.5f, 0), Hand = ShowingHand.Click },
            new ShowingStep(Text("material.2", "Materials that are here have a letter of their own.")) { Does = "material.oak" }
        ])
        {
            OtherWords = Text("material.words", "paint colour color texture wood brick image look surface"),
            Stage = new ShowingStage(Wall),
            Begins = "material", Then = Text("material.then", "Choose one from the list.")
        },
        new("map.inside", Text("inside", "Change only one part of a block"), Text("inside.answer", "Tab goes into the selected block. Pick a corner, an edge or a face and move it. Everything else rests until you leave."),
        [
            new ShowingStep(Text("inside.1", "Select the block.")) { At = new Vector3(0, 1, 1), Hand = ShowingHand.Click },
            new ShowingStep(Text("inside.2", "Edit works inside of it.")) { Does = "map.edit_mode" },
            new ShowingStep(Text("inside.3", "Work with edges.")) { Does = "map.edit.edges" },
            new ShowingStep(Text("inside.4", "Pick one.")) { At = new Vector3(0.6f, 2, -1), Hand = ShowingHand.Click },
            new ShowingStep(Text("inside.5", "Move it.")) { Does = "map.move" },
            new ShowingStep(Text("inside.6", "Only up.")) { Does = "map.axis.y" },
            new ShowingStep(Text("inside.7", "Type how far.")) { Types = "1" },
            new ShowingStep(Text("inside.8", "Enter keeps it.")) { Does = "done" },
            new ShowingStep(Text("inside.9", "And out again.")) { Does = "map.edit_mode" }
        ])
        {
            OtherWords = Text("inside.words", "edit mode vertex vertices corner edge roof slope shape only inside points modify"),
            Stage = new ShowingStage(House) { Room = 0.3f },
            Begins = "map.edit_mode", Then = Text("inside.then", "1, 2 and 3 choose corners, edges or faces. Tab leaves.")
        },
        new("map.prefab", Text("prefab", "Use the same thing in many places"), Text("prefab.answer", "Make it a prefab. All its copies stay linked: change the prefab once, and it changes everywhere."),
        [
            new ShowingStep(Text("prefab.1", "Select what belongs to it.")) { At = new Vector3(0, 0.5f, 0.125f), Hand = ShowingHand.Click },
            new ShowingStep(Text("prefab.2", "Everything has a name in the search.")) { Does = "search" },
            new ShowingStep(Text("prefab.3", "Write what you want.")) { Types = "make prefab" },
            new ShowingStep(Text("prefab.4", "Take it.")) { Presses = "Enter" },
            new ShowingStep(Text("prefab.5", "Here it gets a name, and Enter makes it. This is only an example, so I leave it.")) { Presses = "Esc" }
        ])
        {
            OtherWords = Text("prefab.words", "prefab linked copy copies instance instances reuse component symbol block library many places"),
            Stage = new ShowingStage(Tree) { Room = 0.3f },
            Begins = "make_prefab"
        },
        new("map.top", Text("top", "Look at the level from the top"), Text("top.answer", "The wheel turns the view: V and the first letter of the side. V twice goes back to where you were."),
        [
            new ShowingStep(Text("top.1", "The view is on the wheel, whatever you do.")) { At = new Vector3(0.5f, 0, 1), Does = "view.top" },
            new ShowingStep(Text("top.2", "V twice goes back.")) { Does = "view.before" }
        ])
        {
            OtherWords = Text("top.words", "plan above view front side left right direction camera map perspective 3d back"),
            Stage = new ShowingStage(Wall),
            Begins = "view.top"
        },
        new("map.cut_open", Text("cut_open", "Cut a view open to see inside"), Text("cut_open.answer", "The view is cut open at the selection or in the middle. Drag its arrows to go deeper. The level itself stays whole."),
        [
            new ShowingStep(Text("cut_open.1", "Cut the view open.")) { At = new Vector3(0, 1.5f, 2), Does = "map.section" },
            new ShowingStep(Text("cut_open.2", "Once more, and it is whole again.")) { Does = "map.section" }
        ])
        {
            OtherWords = Text("cut_open.words", "section slice inside cross cutaway interior floor plan see through hidden room"),
            Stage = new ShowingStage(Room),
            Begins = "map.section", Then = Text("cut_open.then", "Drag the arrows of the cut to go deeper.")
        },
        new("map.many", Text("many", "Find many things and select them"), Text("many.answer", "Search for a part of their name. Enter takes the first, and Shift+Enter all of them."),
        [
            new ShowingStep(Text("many.1", "Open the search.")) { Does = "search" },
            new ShowingStep(Text("many.2", "Write a part of the name.")) { Types = "pillar" },
            new ShowingStep(Text("many.3", "Shift and Enter take all of them.")) { Presses = "Shift+Enter" }
        ])
        {
            OtherWords = Text("many.words", "search all same name several multiple select everything objects lost"),
            Stage = new ShowingStage(Pillars),
            Begins = "search"
        }
    ];

    private string Text(string name, string english)
    {
        return texts.Text($"ready.{name}", english);
    }
}
