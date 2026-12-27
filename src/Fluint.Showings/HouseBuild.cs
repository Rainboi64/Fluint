//
// HouseBuild.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;

namespace Fluint.Showings;

/// <summary>What somebody can build who opens Fluint for the first time: a small house, in seven steps. Only these lines know that it is one.</summary>
public sealed class HouseBuild(ILocalizationManager? texts = null) : IShowingSource
{
    private const string Floor = "floor", Room = "room", Roof = "roof";

    public IReadOnlyList<Showing> Showings =>
    [
        new("build.house", Text("title", "Build a small house"), Text("answer", "Seven steps with the real tools, in a level that stays yours. You can leave at any time."),
        [
            new ShowingStep(Text("floor", "Draw a floor on the grass, and type how thick it is."))
            {
                Goal = new ShowingGoal(ShowingSign.Thing) { Name = Floor, Least = new Vector3(3, 0, 3) },
                Parts =
                [
                    new ShowingStep(Text("floor.1", "Take the block tool.")) { Does = "create_box" },
                    new ShowingStep(Text("floor.2", "Drag from one corner to the other.")) { At = new Vector3(-4, 0, -3), Hand = ShowingHand.Drag, To = new Vector3(4, 0, 3) },
                    new ShowingStep(Text("floor.3", "Type how thick it is.")) { Types = "0.25" },
                    new ShowingStep(Text("keep", "Enter keeps it.")) { Does = "map.build" }
                ]
            },
            new ShowingStep(Text("room", "Draw a room on the floor, and type how high it is."))
            {
                Goal = new ShowingGoal(ShowingSign.Space) { Name = Room, Of = Floor, Least = new Vector3(2, 1.5f, 2) },
                Parts =
                [
                    new ShowingStep(Text("room.1", "Take the room: walls, a floor and a ceiling.")) { Does = "create_room" },
                    new ShowingStep(Text("room.2", "Draw it on the floor."))
                    {
                        Spot = new ShowingSpot(Floor, new Vector3(0, 1, 0), new Vector3(0.5f, 0, 0.5f)), Hand = ShowingHand.Drag,
                        ToSpot = new ShowingSpot(Floor, new Vector3(1, 1, 1), new Vector3(-0.5f, 0, -0.5f))
                    },
                    new ShowingStep(Text("room.3", "Type how high it is.")) { Types = "2.75" },
                    new ShowingStep(Text("keep", "Enter keeps it.")) { Does = "map.build" }
                ]
            },
            new ShowingStep(Text("door", "Draw a door on a wall, down to the floor. A minus cuts it out."))
            {
                Goal = new ShowingGoal(ShowingSign.Opening) { Of = Room, Least = new Vector3(0.5f, 1.5f, 0), Below = 0.4f },
                Parts = Hole(new Vector3(0.3f, 0, 1), 0.5f, 2, 0, Text("door.1", "Draw it on the wall."))
            },
            new ShowingStep(Text("windows", "Cut two windows in the same way."))
            {
                Goal = new ShowingGoal(ShowingSign.Opening) { Of = Room, Least = new Vector3(0.3f, 0.3f, 0), Above = 0.41f, Count = 2 },
                Parts = [.. Hole(new Vector3(0.58f, 0, 1), 0.5f, 2, 0.8f, Text("windows.1", "Draw it on the wall.")), .. Hole(new Vector3(0.83f, 0, 1), 0.5f, 2, 0.8f, Text("windows.2", "And one more."))]
            },
            new ShowingStep(Text("roof", "Draw a roof from corner to corner, and type how high it is."))
            {
                Goal = new ShowingGoal(ShowingSign.Cover) { Name = Roof, Of = Room },
                Parts =
                [
                    new ShowingStep(Text("roof.1", "The roof is behind the room.")) { Does = "create_gable_roof" },
                    new ShowingStep(Text("roof.2", "Draw it over the walls."))
                    {
                        Spot = new ShowingSpot(Room, new Vector3(0, 1, 0)), Hand = ShowingHand.Drag, ToSpot = new ShowingSpot(Room, new Vector3(1, 1, 1))
                    },
                    new ShowingStep(Text("roof.3", "Type how high it is.")) { Types = "2" },
                    new ShowingStep(Text("keep", "Enter keeps it.")) { Does = "map.build" }
                ]
            },
            new ShowingStep(Text("material", "Click a wall and give it a material."))
            {
                Goal = new ShowingGoal(ShowingSign.Material) { Of = Room }, Repeats = true,
                Parts =
                [
                    new ShowingStep(Text("material.1", "Click a wall.")) { Spot = new ShowingSpot("", new Vector3(0.45f, 0.5f, 1)), Hand = ShowingHand.Click },
                    new ShowingStep(Text("material.2", "Each material has a letter.")) { Does = "material.plaster" }
                ]
            },
            new ShowingStep(Text("look", "Now look at it in Render."))
            {
                Goal = new ShowingGoal(ShowingSign.Look) { Look = ViewLooks.Materials },
                Parts = [new ShowingStep(Text("look.1", "Render shows it in the light.")) { Does = $"look.{ViewLooks.Materials}" }]
            }
        ])
        {
            Sample = "small-house", Invites = Text("invites", "New here? Build a small house"), Then = Text("then", "That is your house. Turn the view and look at it from all sides."),
            OtherWords = Text("words", "first start begin beginner learn tutorial lesson introduction house home new practice")
        }
    ];

    // Drawn from the top down, so that it is clear which corner one is at.
    private IReadOnlyList<ShowingStep> Hole(Vector3 part, float half, float top, float bottom, string says)
    {
        return
        [
            new ShowingStep(Text("hole.1", "Take the block tool.")) { Does = "create_box" },
            new ShowingStep(says) { Spot = new ShowingSpot(Room, part, new Vector3(-half, top, 0)), Hand = ShowingHand.Drag, ToSpot = new ShowingSpot(Room, part, new Vector3(half, bottom, 0)) },
            new ShowingStep(Text("hole.2", "A minus goes in, and 1 is right through.")) { Types = "-1" },
            new ShowingStep(Text("keep", "Enter keeps it.")) { Does = "map.build" }
        ];
    }

    private string Text(string name, string english)
    {
        return texts.Text($"house.{name}", english);
    }
}
