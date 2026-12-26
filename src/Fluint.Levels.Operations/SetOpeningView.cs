//
// SetOpeningView.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

public sealed record SetOpeningViewRequest
{
    [Description("false takes it away: the level then opens where the person was in it last.")]
    public bool View
    {
        get;
        init;
    } = true;

    [Description("Where the camera is.")]
    public Vector3? Position
    {
        get;
        init;
    }

    [Description("What it looks at.")]
    public Vector3? Target
    {
        get;
        init;
    }

    [Description("The vertical angle of view in degrees, 10 to 120. 60 unless said.")]
    public float? Angle
    {
        get;
        init;
    }

    [Description("The name of the look of the 3D view, as the command map-look lists them. \"\" for the one that the person has chosen.")]
    public string? Look
    {
        get;
        init;
    }
}

public sealed class SetOpeningView : LevelOperation<SetOpeningViewRequest>
{
    public override string Name => "set_opening_view";

    public override string Description =>
        "Says what the 3D view shows when somebody opens the level: where the camera is, what it looks at and with which look. What is left out stays as it is. The flat views stay as the person has them. It changes nothing on the screen now.";

    protected override void Execute(SetOpeningViewRequest request, IEditContext context)
    {
        var (before, entry) = (context.Document.OpeningView, context.Document.OpeningViewEntry());
        if (!request.View)
        {
            if (request.Position != null || request.Target != null || request.Angle != null || request.Look != null)
            {
                throw new LevelEditException("invalid_view", "A view that is taken away has no camera and no look.", "Leave out \"view\": false to change it.");
            }

            if (entry is { } known)
            {
                context.Delete(known);
            }

            return;
        }

        if ((request.Position ?? before?.Position) is not { } position || (request.Target ?? before?.Target) is not { } target)
        {
            throw new LevelEditException("invalid_view", "The level has no opening view yet, so it needs \"position\" and \"target\".", "map-camera says where the camera of the person is.");
        }

        if (Exact.Same(position, target))
        {
            throw new LevelEditException("invalid_view", "The camera is where it looks at.");
        }

        var angle = request.Angle ?? before?.Angle ?? OpeningView.UsualAngle;
        if (!(angle is >= 10 and <= 120))
        {
            throw new LevelEditException("out_of_range", "The angle of view is 10 to 120 degrees.");
        }

        var look = request.Look ?? before?.Look;
        context.Set(entry ?? context.CreateSetting(), new OpeningView(position, target, angle, string.IsNullOrWhiteSpace(look) ? null : look.Trim()));
    }
}
