//
// MaterialCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Levels.Commands;

/// <summary>What the commands for materials share.</summary>
public abstract class MaterialCommand<TArguments>(LevelWorkspace? workspace, IMaterials? materials, IPrefabs? prefabs = null)
    : LevelCommand<TArguments>(workspace, prefabs) where TArguments : class
{
    protected IMaterials Materials => Need(materials);

    /// <summary>For the message about a change, which the person at the screen reads as well.</summary>
    protected string Caller => Context.Caller.Name;

    /// <exception cref="LevelEditException">One is not <c>part.value=text</c>.</exception>
    protected static IReadOnlyList<KeyValuePair<string, string>> Pairs(IEnumerable<string> entries)
    {
        return [.. entries.Select(entry => entry.Split('=', 2) switch
        {
            [var name, var text] => new KeyValuePair<string, string>(name.Trim(), text),
            [var part] when !part.Contains('.') => new KeyValuePair<string, string>(part.Trim(), ""),
            _ => throw new LevelEditException("invalid_value", $"\"{entry}\" is not part.value=text.", "For example surface.color=#7fa650, or only the name of a part to add it.")
        })];
    }

    protected CommandResult Changed(MaterialChange? change, string? note = null)
    {
        return change == null
            ? Answer(new { Changed = false }, "Nothing changed: the material has these values already.")
            : Answer(new { Changed = true, change.Materials, Notes = Notes(change, note) }, string.Join(' ', [change.Text, .. Notes(change, note) ?? []]));
    }

    private IReadOnlyList<string>? Notes(MaterialChange change, string? note)
    {
        return change.Materials.SelectMany(name => Materials.Find(name)?.Problems ?? []).Take(5).Concat(note == null ? [] : [note]).ToList() is { Count: > 0 } notes ? notes : null;
    }

    protected static object Describe(ValueInfo value)
    {
        return new
        {
            value.Name, value.Title, value.Description, Type = value.Kind, Default = value.Default == null ? (JsonElement?)null : Json(value.Default), value.Min, value.Max, value.Unit, value.Choices,
            Files = value.Endings, Optional = value.IsOptional ? true : (bool?)null
        };
    }

    protected static string TextOf(ScriptProblem problem)
    {
        return $"{(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message}{(problem.Hint == null ? "" : $" {problem.Hint}")}";
    }

    protected static JsonElement Json(string text)
    {
        return JsonDocument.Parse(text).RootElement;
    }
}

[Command("materials", "Lists the materials of the project: files that all levels share. A material that only has a name, and no file, is not listed. " +
                      "See material for one with all its values.", Access = CommandAccess.Read)]
public sealed class MaterialList(LevelWorkspace? workspace = null, IMaterials? materials = null, IMaterialScripts? scripts = null) : MaterialCommand<NoArguments>(workspace, materials)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var all = Materials.All;
        var problem = Materials.Problem;
        var lines = all.Select(material => $"{material.Name}  {ColorOf(material)?.ToString() ?? "-"}  {string.Join(", ", material.Parts.Select(part => part.Key))}{(material.Script == null ? "" : $"  calculated by {material.Script}")}" +
                                           (material.Problems.Count > 0 ? $"  ! {string.Join(" ", material.Problems)}" : ""));
        return Answer(new
            {
                Materials = all.Select(material => new
                {
                    material.Name, Color = ColorOf(material)?.ToString(), material.Surface.Image, material.Script, Parts = material.Parts.Select(part => part.Key),
                    Problems = material.Problems.Count > 0 ? material.Problems : null
                }),
                Problem = problem
            },
            TextFor($"{all.Count} materials.", () => all.Count == 0 && problem == null ? "The project has no files of materials yet. material-make makes one."
                : string.Join('\n', problem == null ? lines : lines.Append(problem))));
    }

    // Of one with a script: what it looks like on the whole.
    private MaterialColor? ColorOf(Material material)
    {
        return material.Script == null ? material.Surface.Color : scripts?.Load(material.Name)?.Average.Color ?? material.Surface.Color;
    }
}

[Command("material", "Shows a material: every part with its values, what is wrong with it, and which levels and prefabs use it.", Access = CommandAccess.Read)]
public sealed class MaterialShow(LevelWorkspace? workspace = null, IMaterials? materials = null, IMaterialPalette? palette = null, ILevelLinks? links = null,
    IMaterialImages? images = null, IMaterialScripts? scripts = null)
    : MaterialCommand<MaterialShow.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var (name, material) = (arguments.Name, Materials.Find(arguments.Name));
        var known = Materials.PartsOf(name).ToDictionary(part => part.Name);
        var users = Need(links).UsersOf(MaterialFiles.PathFor(name)).Select(user => user.ToString()).Distinct().Order(StringComparer.Ordinal).ToList();
        var color = (material?.Script == null ? null : scripts?.Load(name)?.Average.Color)?.ToString() ?? material?.Surface.Color?.ToString() ?? palette?.Guess(name).ToString();
        var parts = (material?.Parts ?? PropertyMap.Empty).Select(part => (part.Key, part.Value, IsKnown: known.ContainsKey(part.Key))).ToList();
        var lines = new List<string> { material == null ? $"{name} has no file, so its colour {color} comes from its name. material-make makes a file." : $"{material.Path}  {color}" };
        lines.AddRange(parts.Select(part => $"{part.Key}{(part.IsKnown ? "" : " (of a module that is not loaded; it stays in the file)")}: {part.Value.ReplaceLineEndings("").Replace("    ", " ").Replace("  }", " }")}"));
        var problems = material?.Problems.ToList() ?? [];
        var settings = material?.Script == null ? null : known.GetValueOrDefault(MaterialSettings.Name)?.Values;
        if (settings != null)
        {
            var own = material!.TryGet<MaterialSettings>(out var set) ? set.Values : PropertyMap.Empty;
            lines.Add($"What it looks like is calculated by {material.Script}.{(settings.Count == 0 ? "" : $" Its settings: {string.Join(", ", settings.Select(setting => $"{setting.Name} = {own[setting.Name] ?? setting.Default} ({setting.Expected})"))}.")}");
            problems.AddRange(scripts?.ProblemsOf(name).Select(TextOf) ?? []);
        }

        if (images?.Find(name) is { } image)
        {
            if (image.Pixels == null && image.Problem == null)
            {
                lines.Add($"{image.Name} is being read.");
            }
            else if (image.Problem != null && !problems.Any(problem => problem.Contains(image.Name)))
            {
                problems.Add(image.Problem);
            }
        }

        lines.AddRange(problems);
        lines.Add(users.Count == 0 ? "Nothing uses it." : $"Used in {string.Join(", ", users)}.");
        return Answer(new
            {
                Name = name, File = material?.Path, Color = color, IsColorGuessed = material is not ({ Script: not null } or { Surface.Color: not null }), material?.Script, Settings = settings?.Select(Describe),
                Parts = parts.ToDictionary(part => part.Key, part => Json(part.Value)),
                PartsOfMissingModules = parts.Where(part => !part.IsKnown).Select(part => part.Key).ToList() is { Count: > 0 } unknown ? unknown : null,
                Problems = problems.Count > 0 ? problems : null, UsedIn = users
            },
            TextFor(lines[0], () => string.Join('\n', lines)));
    }

    public sealed class Arguments
    {
        [Parameter("The name as faces use it, such as \"wood\" or \"roof/tiles\".")]
        public required string Name
        {
            get;
            init;
        }
    }
}

[Command("material-check", "Checks a material and says everything that is wrong with it, also what a graphics card cannot do of its script, with the box. A script is a material when it has the box " +
                            "\"surface\": materials/rust.script is the material \"rust\", and file-write makes it. See script-boxes for the boxes.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public sealed class MaterialCheck(LevelWorkspace? workspace = null, IMaterials? materials = null, IMaterialScripts? scripts = null, IMaterialImages? images = null)
    : MaterialCommand<MaterialShow.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(MaterialShow.Arguments arguments)
    {
        var name = arguments.Name;
        var material = Materials.Find(name) ?? throw new LevelEditException("unknown_material", $"There is no material \"{name}\", or only its name is used and it has no file.", "materials lists them.");
        var problems = material.Problems.ToList();
        problems.AddRange(Enum.GetValues<MaterialImageKind>().Select(kind => images?.Load(name, kind)?.Problem).OfType<string>().Where(problem => !problems.Contains(problem)));
        var found = material.Script == null ? [] : Need(scripts).ProblemsOf(name);
        problems.AddRange(found.Select(TextOf));
        var isWorking = material.Script == null || found.All(problem => !problem.IsError);
        var isShown = material.Script != null && scripts!.Load(name) != null;
        var lines = problems.Count > 0 ? problems.Select(problem => $"  {problem}").Prepend($"{material.Path}:") : [$"{material.Path} is right."];
        return Answer(new { material.Name, File = material.Path, material.Script, Works = isWorking, ShowsOlderVersion = !isWorking && isShown ? true : (bool?)null, Problems = problems },
            string.Join('\n', !isWorking ? lines.Append(isShown ? "  Until that is corrected, the last version that worked is shown." : "  Until that is corrected, its colour is shown.") : lines));
    }
}

[Command("material-parts", "Lists the parts that a material can have, with the values in them, their limits and defaults. \"surface\" is what it looks like; others come from modules.",
    Access = CommandAccess.Read)]
public sealed class MaterialPartList(LevelWorkspace? workspace = null, IMaterials? materials = null) : MaterialCommand<MaterialPartList.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var all = Materials.Parts;
        var parts = arguments.Part == null ? all : [.. all.Where(part => part.Name == arguments.Part)];
        if (parts.Count == 0)
        {
            throw new LevelEditException("unknown_part", $"No loaded module has a part \"{arguments.Part}\".", $"There are: {string.Join(", ", all.Select(part => part.Name))}.");
        }

        return Answer(new { Parts = parts.Select(part => new { part.Name, part.Title, part.Description, part.Module, Values = part.Values.Select(Describe), part.Problem }) },
            TextFor($"{parts.Count} parts.", () => string.Join('\n', parts.SelectMany(part => part.Values
                .Select(value => $"  {part.Name}.{value.Name}  {value.Expected}{(value.Unit == null ? "" : $", in {value.Unit}")}, default {value.Default ?? "none"}. {value.Description}")
                .Prepend($"{part.Name}: {part.Description} ({part.Module}){(part.Problem == null ? "" : $" It cannot be used: {part.Problem}")}")))));
    }

    public sealed class Arguments
    {
        [Parameter("Only this part, for example \"surface\".")]
        public string? Part
        {
            get;
            init;
        }
    }
}

[Command("material-make", "Makes a file for a material, which all levels then share. Without a colour, an image and a script it gets the colour that its name has had so far, so nothing looks different. " +
                          "The person at the screen is told; material-undo takes it back.", Access = CommandAccess.Write)]
public sealed class MaterialMake(LevelWorkspace? workspace = null, IMaterials? materials = null, IMaterialPalette? palette = null)
    : MaterialCommand<MaterialMake.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        const string color = $"{MaterialSurface.Name}.color";
        var values = Pairs(arguments.Values).ToList();
        if (values.All(value => value.Key != color && (value.Key is not ($"{MaterialSurface.Name}.image" or $"{MaterialSurface.Name}.script") || value.Value == "")))
        {
            // With an image, a colour would tint it.
            values.Insert(0, new KeyValuePair<string, string>(color, Need(palette).Guess(arguments.Name).ToString()));
        }

        return Changed(Materials.Make(new Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>> { [arguments.Name] = values }, Caller));
    }

    public sealed class Arguments
    {
        [Parameter("The name as faces use it: \"wood\" is the file materials/wood.material, \"roof/tiles\" is in a folder.")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("Values to begin with, as part.value=text, such as surface.color=#7fa650. See material-parts.")]
        public string[] Values
        {
            get;
            init;
        } = [];
    }
}

[Command("material-set", "Changes values of a material, all given ones or none. Every face made of it changes, in every level. It is saved at once, and the person at the screen is told. " +
                         "material-undo takes it back; undo in a level does not. See material-parts for the values. The settings of a material that is a script are settings.Name=value; material shows them.", Access = CommandAccess.Write)]
public sealed class MaterialSet(LevelWorkspace? workspace = null, IMaterials? materials = null) : MaterialCommand<MaterialSet.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return arguments.Values.Length == 0
            ? throw new LevelEditException("invalid_value", "There is nothing to change.", "Give at least one part.value=text, for example surface.color=#7fa650.")
            : Changed(Materials.Set(arguments.Name, Pairs(arguments.Values), Caller), TintNote(arguments));
    }

    // The colour was often there before the image, to stand in for it.
    private string? TintNote(Arguments arguments)
    {
        return Pairs(arguments.Values).Any(value => value is { Key: $"{MaterialSurface.Name}.image", Value: not "" })
               && Materials.Find(arguments.Name)?.Surface.Color is { } color && color != new MaterialColor(255, 255, 255)
            ? $"Its colour {color} tints the image; {MaterialSurface.Name}.color= with nothing after it shows the image as it is."
            : null;
    }

    public sealed class Arguments
    {
        [Parameter("The material.")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("One or more part.value=text, for example surface.color=#7fa650 surface.width=2. Nothing after the = takes an optional value away. The name of a part alone adds it with its defaults.")]
        public required string[] Values
        {
            get;
            init;
        }
    }
}

[Command("material-remove-part", "Takes a part out of a material, also one of a module that is not loaded. material-undo brings it back.", Access = CommandAccess.Write)]
public sealed class MaterialRemovePart(LevelWorkspace? workspace = null, IMaterials? materials = null)
    : MaterialCommand<MaterialRemovePart.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Changed(Materials.RemovePart(arguments.Name, arguments.Part, Caller));
    }

    public sealed class Arguments
    {
        [Parameter("The material.")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("The part, for example \"fire\".")]
        public required string Part
        {
            get;
            init;
        }
    }
}

[Command("material-delete", "Deletes the file of a material. One that a level or prefab uses is only deleted with break_links. material-undo brings it back.", Access = CommandAccess.Write)]
public sealed class MaterialDelete(LevelWorkspace? workspace = null, IMaterials? materials = null, ILevelLinks? links = null)
    : MaterialCommand<MaterialDelete.Arguments>(workspace, materials)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        if (!arguments.BreakLinks)
        {
            LinkCheck.Refuse(Need(links), MaterialFiles.PathFor(arguments.Name), false);
        }

        return Changed(Materials.Delete(arguments.Name, Caller));
    }

    public sealed class Arguments
    {
        [Parameter("The material.")]
        public required string Name
        {
            get;
            init;
        }

        [Parameter("Delete it although it is used. The faces keep its name, and look as the name suggests.")]
        public bool BreakLinks
        {
            get;
            init;
        }
    }
}

[Command("material-undo", "Takes back the newest change of a material, whoever made it. Repeat it for the ones before. Levels have an undo of their own.", Access = CommandAccess.Write)]
public sealed class MaterialUndo(LevelWorkspace? workspace = null, IMaterials? materials = null) : MaterialCommand<NoArguments>(workspace, materials)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        return Changed(Materials.Undo(Caller));
    }
}

[Command("materials-from-level", "Turns the colours that were set in the current level into files of materials, so that all levels share them. The level looks the same afterwards. " +
                                 "Existing files are never changed: a colour that differs from them stays in the level. Two undo steps: undo in the level, and material-undo for the files.",
    Access = CommandAccess.Write)]
public sealed class MaterialsFromLevel(LevelWorkspace? workspace = null, IMaterials? materials = null, ILevelEditor? editor = null, IPrefabs? prefabs = null)
    : MaterialCommand<NoArguments>(workspace, materials, prefabs)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var level = Level;
        var looks = new SortedDictionary<string, List<Entity>>(StringComparer.Ordinal);
        foreach (var entity in level.Everything())
        {
            if (level.Registry.TryGet<MaterialLook>(entity, out var look) && MaterialColor.TryParse(look.Color, out _))
            {
                looks.TryAdd(look.Material, []);
                looks[look.Material].Add(entity);
            }
        }

        var kept = new List<string>();
        var shared = new List<string>();
        var wanted = new Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>>();
        foreach (var name in looks.Keys)
        {
            var color = level.ColorSetFor(name)!.Value;
            if (level.Prefabs.ColorSetFor(name) is { } inside && inside != color)
            {
                kept.Add($"\"{name}\" stays in the level: a prefab in it has another colour, {inside}, which would show instead.");
            }
            else if (Materials.Find(name) is not { } material)
            {
                wanted.Add(name, [new KeyValuePair<string, string>($"{MaterialSurface.Name}.color", color.ToString())]);
            }
            else if (material.Surface.Color == color)
            {
                shared.Add(name);
            }
            else
            {
                kept.Add($"\"{name}\" stays in the level: {material.Path} {(material.Surface.Color is { } other ? $"has another colour, {other}" : "has no colour")}.");
            }
        }

        var change = wanted.Count == 0 ? null : Materials.Make(wanted, Caller, kept);
        var made = change?.Materials ?? [];
        var cleared = made.Concat(shared).SelectMany(name => looks[name]).ToList();
        var result = cleared.Count == 0 ? null : Need(editor).Edit(Session, "materials from level", context =>
        {
            foreach (var entity in cleared)
            {
                context.Delete(entity);
            }
        });
        if (result is { Ok: false })
        {
            if (change != null)
            {
                Materials.Undo(Caller);
            }

            return Failed(result.Error!, prefix: "Nothing was changed. ");
        }

        var text = looks.Count == 0 ? "No colour is set in this level."
            : string.Create(CultureInfo.InvariantCulture, $"Made {made.Count} files{(made.Count == 0 ? "" : $": {string.Join(", ", made)}")}.") +
              (shared.Count == 0 ? "" : $" {string.Join(", ", shared)} had the same colour in a file already.") +
              (cleared.Count == 0 ? "" : " Save the level to keep that it uses them.");
        return Answer(new { Made = made, Shared = shared, Kept = kept }, string.Join('\n', [text, .. kept]));
    }
}
