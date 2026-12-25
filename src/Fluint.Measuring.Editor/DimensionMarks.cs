//
// DimensionMarks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring.Editor;

/// <summary>A dimension that is there and can be seen.</summary>
internal sealed record DimensionMark(StableId Id, Dimension Dimension, DimensionReading Reading);

/// <summary>What the dimensions of a level show. Measured again only when the level has changed, or while it runs.</summary>
internal sealed class DimensionMarks(IDimensions? dimensions)
{
    private (LevelDocument? Document, long Revision) _of;
    private bool _isMoved;
    private List<DimensionMark> _all = [];

    /// <summary>Those of the level that are not hidden. Nothing while dimensions are not shown.</summary>
    public IReadOnlyList<DimensionMark> Shown(IMapContext context)
    {
        if (dimensions == null || !context.State.ShowsDimensions)
        {
            return [];
        }

        var document = context.Document;
        var isMoving = document.Motion.State != MotionState.Stopped;
        if (_of == (document, document.Revision) && (_all.Count == 0 || (!isMoving && !_isMoved)))
        {
            return _all;
        }

        (_of, _isMoved) = ((document, document.Revision), isMoving);
        _all = [];
        foreach (var row in document.Registry.View<Dimension>())
        {
            if (!document.IsHidden(row.Entity))
            {
                _all.Add(new DimensionMark(document.IdOf(row.Entity), row.Item1, dimensions.Read(document, row.Item1)));
            }
        }

        return _all;
    }
}
