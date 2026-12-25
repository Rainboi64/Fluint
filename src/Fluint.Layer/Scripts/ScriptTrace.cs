//
// ScriptTrace.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Scripts;

/// <summary>What one wants to know a run about: the object that it runs for, and the cell. An event that runs only once is told in any case.</summary>
/// <param name="Object">Where the object is, or null for none. The one is meant whose middle is nearest to its middle.</param>
/// <param name="Place">A place in the cell, or null for none.</param>
public sealed record ScriptWatch(LevelBounds? Object = null, Vector3? Place = null);

/// <summary>Which way a script went the last time, and what its boxes gave.</summary>
/// <param name="Ticks">After how many moments.</param>
/// <param name="Ways">The white outputs that were used: the box, as in <see cref="ScriptReading.LabelOf" />, and the name of the output.</param>
/// <param name="Values">What each output gave last, as a short text for people.</param>
public sealed record ScriptTrace(long Ticks, IReadOnlySet<(string Box, string Way)> Ways, IReadOnlyDictionary<(string Box, string Output), string> Values);
