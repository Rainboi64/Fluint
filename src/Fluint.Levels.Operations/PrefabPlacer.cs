//
// PrefabPlacer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json.Nodes;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>A prefab that is dragged into a view becomes a linked copy.</summary>
public sealed class PrefabPlacer : IFilePlacer
{
    public bool CanPlace(string path)
    {
        return LevelFiles.IsPrefab(path);
    }

    public JsonObject Place(string path, Vector3 position)
    {
        // "door.prefab" without a folder means prefabs/door.prefab everywhere, so that would be another file.
        return path.Contains('/')
            ? new JsonObject { ["op"] = "place_copy", ["prefab"] = path, ["position"] = new JsonArray(position.X, position.Y, position.Z) }
            : throw new LevelEditException("invalid_path", $"\"{path}\" is not in a folder. Prefabs can only be placed from one.",
                $"Move it into the folder {LevelFiles.PrefabFolder}.");
    }
}
