//
// Translate.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

public sealed class Translate : LevelOperation<TranslateRequest>
{
    public override string Name => "translate";

    public override string Description =>
        "Moves objects by a distance.";

    protected override void Execute(TranslateRequest request, IEditContext context)
    {
        var by = context.Snap(request.By);
        var objects = context.FindMovable(request.Objects);
        var ends = new JointEnds(context, objects, point => point + by);
        foreach (var entity in objects)
        {
            var pose = context.Document.PoseOf(entity);
            context.Place(entity, pose with { Position = pose.Position + by }, objects);
        }

        ends.Keep();
    }
}
