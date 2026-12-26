//
// Airflow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Air;

/// <inheritdoc cref="IAirflow" />
public sealed class Airflow : IAirflow
{
    public IAirShape ShapeOf(IReadOnlyList<LevelPiece> pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        return new Outside(pieces).Look();
    }
}
