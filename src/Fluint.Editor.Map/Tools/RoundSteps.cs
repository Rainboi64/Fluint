//
// RoundSteps.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>How many steps the edges get that are being rounded, with the key for "how many".</summary>
/// <param name="map">The editor.</param>
/// <param name="round">Has the number.</param>
/// <param name="texts">The translations.</param>
internal sealed class RoundSteps(MapController map, RoundAction round, ILocalizationManager? texts) : IMapCounts
{
    private readonly TypedNumber _typed = new();

    public bool IsOn
    {
        get;
        private set;
    }

    public string Hint(IMapContext context)
    {
        var key = MapKeys.Of(context).NameOf(MapKeys.Counts);
        return IsOn ? texts.Text("round.hint.counting", "Scroll or digits: how many steps, 1 is a bevel   {0}: back", key)
            : texts.Text("round.hint.count", "{0}: how many steps", key);
    }

    public void Update(IMapContext context, InputFrame input)
    {
        if (MapKeys.Of(context).IsPressed(input, MapKeys.Counts))
        {
            IsOn = !IsOn;
            _typed.Clear();
            context.Say(""); // So that the line at the bottom shows what it does now.
            input.ConsumeKeyboard();
        }

        if (!IsOn)
        {
            return;
        }

        if (context.Scroll != 0)
        {
            _typed.Clear();
            round.Steps += context.Scroll;
        }
        else if (_typed.Take(input, true))
        {
            input.ConsumeKeyboard();
            if (_typed.Value is >= 1 and var typed) // Anything less is on the way to a number.
            {
                round.Steps = (int)Math.Min(typed, ISolidRounder.MostSteps);
            }
        }
    }

    public IEnumerable<PanelAction> ActionsOf(IMapContext context)
    {
        return IsOn ? _typed.Actions(texts, texts.Text("now.steps", "How many steps"), texts.Text("now.steps.short", "Steps"), true) : [];
    }

    public IEnumerable<WheelSlice> WheelOf(IMapContext context, string behind)
    {
        return WheelChoices.Of(behind, [1, 2, 3, 4, 6, 8, 16], round.Steps, steps => round.Steps = steps);
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (IsOn && painter.View.Id == map.Transform.View)
        {
            painter.Label(map.Pointer + new Vector2(0, 34), round.StepsText, ThemeColor.Accent);
        }
    }
}
