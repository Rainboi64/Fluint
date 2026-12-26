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
                                [{"op":"create_box","name":"floor","min":[-3,-0.25,-2],"max":[3,0,2]},
                                 {"op":"create_box","name":"wall","min":[-2.5,0,-0.25],"max":[2.5,3,0]}]
                                """;

    public IReadOnlyList<Showing> Showings =>
    [
        new("map.door", Text("door", "Cut a door into a wall"), Text("door.answer", "Draw it on the wall with the block tool and push it in. At the far side it goes right through."),
        [
            new ShowingStep(Text("door.1", "Take the block tool.")) { At = new Vector3(-0.5f, 2.25f, 0), Does = "create_box" },
            new ShowingStep(Text("door.2", "Draw the door on the wall.")) { At = new Vector3(-0.5f, 2.25f, 0), Hand = ShowingHand.Drag, To = new Vector3(0.5f, 0, 0) },
            new ShowingStep(Text("door.3", "Push it in. A minus goes into the wall.")) { Types = "-1" },
            new ShowingStep(Text("door.4", "Done.")) { Does = "done" }
        ])
        {
            OtherWords = Text("door.words", "hole opening window doorway gap carve subtract make"), Stage = new ShowingStage(Wall) { From = new Vector3(0.5f, 0.35f, 1) },
            Begins = "map.tool.block", Then = Text("door.then", "Draw the door on your wall. Then push it in, or type how far with a minus, and press Enter.")
        }
    ];

    private string Text(string name, string english)
    {
        return texts.Text($"ready.{name}", english);
    }
}
