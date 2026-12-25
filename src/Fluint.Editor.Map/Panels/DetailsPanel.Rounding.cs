//
// DetailsPanel.Rounding.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

// Round edges: how many steps, and the button that lets the size follow the mouse.
public sealed partial class DetailsPanel
{
    private void DrawRounding(IPanelUi ui, MapController map)
    {
        var follow = map.Follows.Round.Follow;
        if (follow.WhyNot() != null)
        {
            return;
        }

        using (ui.Columns(2))
        {
            var steps = map.Follows.Round.Steps;
            if (ui.Number("round.steps", ref steps, 1, ISolidRounder.MostSteps, Text("round.steps_field", "Steps"), Text("round.steps_field.hint", "1 is a bevel, more is rounder."), 1))
            {
                map.Follows.Round.Steps = steps;
            }

            if (ui.Button("round", follow.Title, hint: map.Keys.NameOf(MapKeys.Round)))
            {
                follow.Begin();
            }
        }
    }
}
