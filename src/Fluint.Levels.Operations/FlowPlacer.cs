//
// FlowPlacer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json.Nodes;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Levels.Operations;

/// <summary>A flow that is dragged into a view becomes a living object.</summary>
public sealed class FlowPlacer : IFilePlacer
{
    public bool CanPlace(string path)
    {
        return FlowFiles.CanGrow(path);
    }

    public JsonObject Place(string path, Vector3 position)
    {
        // "tree.flow" without a folder means flows/tree.flow in the operation, so that would be another file.
        return path.Contains('/')
            ? new JsonObject { ["op"] = "grow", ["flow"] = path, ["position"] = new JsonArray(position.X, position.Y, position.Z) }
            : throw new LevelEditException("invalid_path", $"\"{path}\" is not in a folder. Flows can only be placed from one.", $"Move it into the folder {FlowFiles.Folder}.");
    }
}
