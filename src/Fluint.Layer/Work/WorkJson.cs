//
// WorkJson.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluint.Layer.Work;

/// <summary>
///     Turns objects into the JSON a job carries and back. A job's data, progress and result are always JSON,
///     never objects or closures, so they can be written to disk, shown in a panel, sent to an agent, and read
///     by a newer version of the module that wrote them.
/// </summary>
/// <remarks>
///     The options object is created for every call on purpose. <see cref="JsonSerializerOptions" /> remembers
///     every type it has seen, so one kept in a static field here would hold on to the types of every module
///     that ever queued a job, and .NET cannot unload a module while anything still refers to its types.
/// </remarks>
public static class WorkJson
{
    /// <summary>
    ///     Null becomes JSON <c>null</c>. A <see cref="JsonElement" /> is passed through unchanged.
    /// </summary>
    public static JsonElement From(object value)
    {
        return value is JsonElement element
            ? element
            : JsonSerializer.SerializeToElement(value, value?.GetType() ?? typeof(object), CreateOptions());
    }

    /// <exception cref="JsonException">The JSON does not fit <typeparamref name="T" />.</exception>
    public static T To<T>(JsonElement json)
    {
        // default(JsonElement) is what a request that never set Data has.
        return json.ValueKind == JsonValueKind.Undefined ? default : json.Deserialize<T>(CreateOptions());
    }

    private static JsonSerializerOptions CreateOptions()
    {
        // Web defaults: camelCase names, and any casing accepted when reading, because people type this JSON
        // into the console by hand.
        return new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            // Engine structs such as vectors expose public fields, not properties.
            IncludeFields = true,
            // Enums as names survive someone reordering the members; numbers would not.
            Converters = { new JsonStringEnumConverter() }
        };
    }
}
