//
// KeepRequest.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>What to edit so that a level becomes what a run has made of it. The command and the buttons in the window do the same.</summary>
public static class KeepRequest
{
    /// <param name="document">A level that runs.</param>
    /// <param name="objects">Names or ids of loose things, when only the places of those should be kept.</param>
    /// <returns>JSON for <see cref="ILevelEditor.ExecuteJson" />, which makes one undo step of it.</returns>
    public static string For(LevelDocument document, IReadOnlyList<string>? objects = null)
    {
        System.ArgumentNullException.ThrowIfNull(document);
        var motion = document.Motion;
        var hasValues = objects == null && motion.Fields.Count + motion.Values.Count > 0;
        var edits = new List<object>();
        if (!hasValues || motion.Parts.Any(part => part.IsLoose && part.Motion != RigidMotion.None))
        {
            edits.Add(new { op = "keep_places", objects });
        }

        if (hasValues)
        {
            edits.Add(new { op = "keep_values" });
        }

        return LevelJson.Serialize(edits);
    }
}
