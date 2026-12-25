//
// Requests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Measuring.Editor;

/// <summary>The operations are in another module, so they are asked for as an agent does it: by name.</summary>
internal static class Requests
{
    public static EditResult? Ask(this IMapContext context, object request)
    {
        return context.ExecuteJson(LevelJson.Serialize(request));
    }
}
