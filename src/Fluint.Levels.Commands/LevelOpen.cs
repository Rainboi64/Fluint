//
// LevelOpen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

[Command("level-open", "Makes a level or a prefab the current one: a file of the project, or one that is already open, by its number.",
    Access = CommandAccess.Write)]
public sealed class LevelOpen(LevelWorkspace? workspace = null, ILevelDocuments? documents = null, IVirtualFileSystem? project = null,
    IPrefabs? prefabs = null, IMaterials? materials = null, IMaterialImages? images = null, IMaterialScripts? scripts = null)
    : LevelCommand<LevelOpen.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var open = Workspace.Documents;
        LevelDocument? level;
        if (int.TryParse(arguments.Level, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            level = number >= 1 && number <= open.Count
                ? open[number - 1]
                : throw new LevelEditException("unknown_level", $"There is no open level {number}.",
                    open.Count == 0 ? "None is open." : $"Use 1 to {open.Count}, or a file name.");
        }
        else
        {
            var path = FileOf(arguments.Level);
            level = open.FirstOrDefault(document => document.Path == path);
            if (level == null)
            {
                level = Need(documents).Open(path);
                open.Add(level);
            }
        }

        var hasChanged = documents?.HasChangedOnDisk(level) ?? false;
        if (arguments.Reload && level.Path != null)
        {
            var again = Need(documents).Open(level.Path);
            open[open.IndexOf(level)] = again;
            (level, hasChanged) = (again, false);
        }

        Workspace.Current = level;
        prefabs?.Update(level, TimeSpan.FromSeconds(1));
        var problems = level.PrefabProblems().Select(item => item.Problem).Distinct().ToList();
        List<string> materialProblems = [.. materials?.ProblemsIn(level) ?? [], .. images?.ProblemsIn(level) ?? [], .. scripts?.ProblemsIn(level) ?? []]; // Those that are still being read count as good.
        return Answer(new { Number = open.IndexOf(level) + 1, File = level.Path, Objects = level.Objects().Count, ChangedOnDisk = hasChanged, PrefabProblems = problems.Count > 0 ? problems : null,
                MaterialProblems = materialProblems.Count > 0 ? materialProblems : null },
            $"The current level is {level.Path ?? "a level that was never saved"} with {level.Objects().Count} objects." +
            (hasChanged ? " Its file was changed by something else since it was opened. Set reload to read it again, which loses unsaved changes." : "") +
            (problems.Count > 0 ? $" Copies of prefabs that cannot be shown have a placeholder. {string.Join(" ", problems)}" : "") +
            (materialProblems.Count > 0 ? $" Something is wrong with materials. {string.Join(" ", materialProblems)}" : ""));
    }

    // "house" is found wherever a level of that name usually is, also in the form of older versions.
    private string FileOf(string name)
    {
        if (LevelFiles.IsPrefab(name))
        {
            return new[] { LevelFiles.PathFor(name), name }.FirstOrDefault(place => Need(project).Find(place) is { IsFolder: false })
                   ?? throw new LevelEditException("file_not_found", $"There is no prefab \"{name}\" in the project.",
                       LevelFiles.Everywhere(project!).Where(file => LevelFiles.IsPrefab(file.Name)).Take(20).Select(file => file.Path).ToList() is { Count: > 0 } prefabFiles
                           ? $"There are: {string.Join(", ", prefabFiles)}."
                           : "It has no prefabs yet. The operation make_prefab makes one from objects.");
        }

        var isWhole = LevelFiles.IsLevel(name) || LevelFiles.IsOld(name);
        string[] places = isWhole && name.Contains('/') ? [name]
            : LevelFiles.IsLevel(name) ? [LevelFiles.PathFor(name), name]
            : isWhole ? [name]
            : [LevelFiles.PathFor(name), name + LevelFiles.OldExtension];
        return places.FirstOrDefault(place => Need(project).Find(place) is { IsFolder: false })
               ?? throw new LevelEditException("file_not_found", $"There is no level \"{name}\" in the project.",
                   LevelFiles.In(project!) is { Count: > 0 } files
                       ? $"There are: {string.Join(", ", files.Take(20).Select(file => file.Path))}."
                       : "It has no levels yet.");
    }

    public sealed class Arguments
    {
        [Parameter("A name such as \"house\", a path such as \"levels/house.level\", or the number of an open level. \"door.prefab\" opens a prefab, to change all copies of it. Files of older versions (.fluint) can be opened too.")]
        public required string Level
        {
            get;
            init;
        }

        [Parameter("Read the file again if the level is open already. Loses unsaved changes and the undo history, including those of other users.")]
        public bool Reload
        {
            get;
            init;
        }
    }
}
