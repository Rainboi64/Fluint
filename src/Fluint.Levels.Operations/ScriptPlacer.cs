//
// ScriptPlacer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json.Nodes;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Operations;

/// <summary>A script that is dragged into a view becomes a living object.</summary>
public sealed class ScriptPlacer : IFilePlacer
{
    public bool CanPlace(string path)
    {
        return ScriptFiles.IsScript(path);
    }

    public JsonObject Place(string path, Vector3 position)
    {
        // "tree.script" without a folder means scripts/tree.script in the operation, so that would be another file.
        return path.Contains('/')
            ? new JsonObject { ["op"] = "grow", ["script"] = path, ["position"] = new JsonArray(position.X, position.Y, position.Z) }
            : throw new LevelEditException("invalid_path", $"\"{path}\" is not in a folder. Scripts can only be placed from one.", $"Move it into the folder {ScriptFiles.Folder}.");
    }
}
