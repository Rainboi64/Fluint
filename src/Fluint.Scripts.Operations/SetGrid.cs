//
// SetGrid.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Scripts.Operations;

public sealed record SetGridRequest
{
    [Description("Its name. Scripts with a grid of this name use it.")]
    public required string Grid
    {
        get;
        init;
    }

    [Description("How many cells to the east, up and to the south, such as [128, 1, 128]. 1 up is a flat grid. For one that is there, what is left out stays.")]
    public IReadOnlyList<int>? Size
    {
        get;
        init;
    }

    [Description("The corner with the smallest coordinates, in metres.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("How long a side of a cell is, in metres. 1 when left out.")]
    public float? Cell
    {
        get;
        init;
    }

    [Description("Whether what leaves on one side comes back on the other.")]
    public bool? Wraps
    {
        get;
        init;
    }
}

/// <summary>Makes a grid for values of the level, or changes one.</summary>
public sealed class SetGrid : LevelOperation<SetGridRequest>
{
    public override string Name => "set_grid";

    public override string Description =>
        "Makes a grid that belongs to the level, or changes it. Its cells can have values that scripts share, see set_value. When it gets another size or place, what is in the cells stays where it is in the level.";

    protected override void Execute(SetGridRequest request, IEditContext context)
    {
        var name = SharedEdits.NameOf(request.Grid, "grid");
        if (request.Size is { Count: not 3 })
        {
            throw new LevelEditException("invalid_grid", "A size has three numbers: to the east, up, and to the south.", "For example [128, 1, 128].");
        }

        var values = context.Document.Values;
        var isKnown = values.Grids.TryGetValue(name, out var known);
        if (!isKnown && request.Size == null)
        {
            throw new LevelEditException("no_grid", $"The level has no grid \"{name}\".", "Give it a size to make it.");
        }

        var before = isKnown ? known.Grid : new SharedGrid(name, 1, 1, 1, Vector3.Zero, 1);
        var after = before with { At = request.At ?? before.At, Cell = request.Cell ?? before.Cell, Wraps = request.Wraps ?? before.Wraps };
        if (request.Size is { } size)
        {
            after = after with { East = size[0], Up = size[1], South = size[2] };
        }

        SharedEdits.Check(after);
        var own = isKnown ? values.All.Values.Select(pair => pair.Value).Where(value => value.Grid == name).ToList() : [];
        if (after.Up > 1 && own.FirstOrDefault(value => context.Document.Objects().Any(entity => context.Document.Registry.TryGet<HeightSurface>(entity, out var surface) && surface.Value == value.Name)) is { Name: { } used })
        {
            throw new LevelEditException("invalid_grid", $"A surface is as high as \"{used}\" says, so its grid has to stay flat.", "Its size up is 1.");
        }

        if (isKnown && before != after with { Wraps = before.Wraps })
        {
            foreach (var value in own)
            {
                SharedEdits.Move(context, value, before.Info, after);
            }
        }

        context.Set(isKnown ? known.Entity : context.CreateSetting(), after);
    }
}

public sealed record RemoveGridRequest
{
    [Description("Its name.")]
    public required string Grid
    {
        get;
        init;
    }
}

public sealed class RemoveGrid : LevelOperation<RemoveGridRequest>
{
    public override string Name => "remove_grid";

    public override string Description => "Takes a grid out of the level. No value may be in its cells any more.";

    protected override void Execute(RemoveGridRequest request, IEditContext context)
    {
        var (entity, grid) = SharedEdits.Grid(context.Document, request.Grid);
        var used = context.Document.Values.All.Values.Where(pair => pair.Value.Grid == grid.Name).Select(pair => pair.Value.Name).ToList();
        if (used.Count > 0)
        {
            throw new LevelEditException("in_use", $"The cells of \"{grid.Name}\" have {string.Join(", ", used)}.", "Take those out first with remove_value.");
        }

        context.Delete(entity);
    }
}
