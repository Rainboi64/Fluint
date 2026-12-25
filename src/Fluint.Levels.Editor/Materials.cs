//
// Materials.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Editor;

/// <summary>Reads and changes the files of materials.</summary>
/// <param name="workspace">Keeps what was read, and the history.</param>
/// <param name="project">Where the files are. Null when no loaded module provides it: then there are no materials.</param>
/// <param name="logger">Is told about every change, so that nothing an agent does goes unseen.</param>
/// <param name="scripts">Reads which settings a script has. Null when no loaded module does: then they are not checked.</param>
public sealed class Materials(LevelWorkspace workspace, IVirtualFileSystem? project = null, ILogger? logger = null, IScriptFormat? scripts = null) : IMaterials
{
    private const long LargestFile = 64 * 1024;
    private const int MostFiles = 1000;
    private const int LongestName = 100;
    private const int MostSteps = 100;

    // Two writes within one tick of the disk's clock look the same from outside.
    private static readonly TimeSpan CoarsestClock = TimeSpan.FromSeconds(2);

    private MaterialLibrary Library => workspace.Materials;

    public long Version => Look(library => library.Version);

    public IReadOnlyList<Material> All => Look(library => (IReadOnlyList<Material>)[.. library.Entries.Values.Select(entry => entry.Material)]);

    public string? Problem => Look(library => library.Problem);

    public IReadOnlyList<MaterialPartInfo> Parts => new MaterialParts().Infos;

    public IReadOnlyList<MaterialPartInfo> PartsOf(string name)
    {
        var script = Find(name)?.Script;
        return [.. Parts.Where(part => part.Name != MaterialSettings.Name || script != null).Select(part => part.Name == MaterialSettings.Name ? part with { Values = SettingsOf(script!) } : part)];
    }

    public MaterialChange? LastChange => Library.LastChange;

    public Material? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Look(library => library.Entries.GetValueOrDefault(name)?.Material);
    }

    public IReadOnlyList<string> ProblemsIn(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var damaged = All.Where(material => material.Problems.Count > 0).ToList();
        if (damaged.Count == 0)
        {
            return [];
        }

        var used = MaterialFiles.NamesIn(document);
        return [.. damaged.Where(material => used.Contains(material.Name)).SelectMany(material => material.Problems)];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Following the files
    // ---------------------------------------------------------------------------------------------------------

    private T Look<T>(Func<MaterialLibrary, T> question)
    {
        lock (Library.Gate)
        {
            // Asked for before the files are read: what changes meanwhile is seen the next time.
            var (revision, types) = (project?.Revision ?? 0, ComponentTypes.Version);
            if (revision != Library.SeenProject || types != Library.SeenTypes)
            {
                Follow(types != Library.SeenTypes);
                (Library.SeenProject, Library.SeenTypes) = (revision, types);
            }

            return question(Library);
        }
    }

    private void Follow(bool arePartsNew)
    {
        List<FileEntry> files;
        string? problem = null;
        try
        {
            files = project == null ? [] : [.. MaterialFiles.In(project).Take(MostFiles + 1)];
            if (files.Count > MostFiles)
            {
                files.RemoveAt(MostFiles);
                problem = $"Only the first {MostFiles} materials of the project are read.";
            }
        }
        catch (LevelEditException exception)
        {
            Library.Problem = exception.Message; // What was there before is better than nothing.
            return;
        }

        var parts = new Lazy<MaterialParts>(() => new MaterialParts());
        var entries = ImmutableSortedDictionary.CreateBuilder<string, KnownMaterial>(StringComparer.Ordinal);
        var hasChanged = problem != Library.Problem;
        var values = files.Where(file => MaterialFiles.IsMaterial(file.Path)).ToDictionary(file => MaterialFiles.NameOf(file.Path)!);
        var calculated = files.Where(file => !MaterialFiles.IsMaterial(file.Path)).Select(file => MaterialFiles.NameOf(file.Path)!).ToHashSet();
        foreach (var name in values.Keys.Union(calculated))
        {
            var known = arePartsNew ? null : Library.Entries.GetValueOrDefault(name);
            KnownMaterial next;
            if (!values.TryGetValue(name, out var file))
            {
                next = known?.Material.IsOnlyScript == true ? known : OfScript(name);
            }
            else
            {
                var script = calculated.Contains(name) ? MaterialFiles.ScriptFor(name) : null;
                known = known?.Material.IsOnlyScript == true || known?.Beside != script ? null : known;
                next = known != null && known.File == file && known.ReadAt - file.Changed > CoarsestClock && HasSameFiles(known) ? known : Read(name, file, known, parts, script);
            }

            hasChanged |= !ReferenceEquals(next.Material, known?.Material);
            entries[name] = next;
        }

        foreach (var (name, old) in Library.Entries)
        {
            if (!entries.TryGetValue(name, out var next) || next.Entity != old.Entity)
            {
                Library.Registry.Destroy(old.Entity);
                hasChanged = true;
            }
        }

        (Library.Entries, Library.Problem) = (entries.ToImmutable(), problem);
        if (hasChanged)
        {
            Library.Version++;
        }
    }

    // What the script says is for whoever compiles it. Here only counts that it is there.
    private KnownMaterial OfScript(string name)
    {
        var entity = Library.Registry.Create();
        var script = MaterialFiles.ScriptFor(name);
        var material = new Material(name, PropertyMap.Empty, [], Library.Registry, entity) { Script = script, IsOnlyScript = true };
        return new KnownMaterial(material, new FileEntry(script, false, 0, default), DateTime.UtcNow, "", entity, new Dictionary<string, bool>(), script);
    }

    private KnownMaterial Read(string name, FileEntry file, KnownMaterial? known, Lazy<MaterialParts> parts, string? script)
    {
        var (now, fingerprint, isDamaged) = (DateTime.UtcNow, "", false);
        var (texts, problems, files) = (PropertyMap.Empty, new List<string>(), new Dictionary<string, bool>());
        var components = new List<(string Name, object Value)>();
        try
        {
            CheckSize(file);
            var bytes = project!.Read(file.Path);
            fingerprint = LevelReader.FingerprintOf(bytes);
            if (known != null && known.Fingerprint == fingerprint && HasSameFiles(known))
            {
                return known with { File = file, ReadAt = now };
            }

            texts = MaterialText.Read(file.Path, bytes);
            foreach (var (part, json) in texts)
            {
                if (parts.Value.Read(part, json, problems, path => Check(path, files)) is { } component)
                {
                    components.Add(component);
                }
            }
        }
        catch (LevelEditException exception)
        {
            isDamaged = true;
            problems.Add(exception.Message);
        }

        var registry = Library.Registry;
        var entity = registry.Create();
        foreach (var (component, value) in components)
        {
            registry.Apply(Change.ComponentAdded(registry.GetStableId(entity), component, value));
        }

        // The messages about a whole file name it already.
        var material = new Material(name, texts, [.. problems.Select(problem => isDamaged ? problem : $"\"{file.Path}\": {problem}")], registry, entity) { IsDamaged = isDamaged, Script = script };
        return new KnownMaterial(material, file, now, fingerprint, entity, files, script);
    }

    private static void CheckSize(FileEntry file)
    {
        if (file.Size > LargestFile)
        {
            throw new LevelEditException("too_large", $"\"{file.Path}\" is larger than {LargestFile / 1024} KB, so it is not read.", "file-delete moves it to the trash.");
        }
    }

    // An image can come and go without a change of the material.
    private bool HasSameFiles(KnownMaterial known)
    {
        return known.Files.All(file => Check(file.Key, []).Problem == null == file.Value);
    }

    private (string? Problem, bool IsFatal) Check(string path, Dictionary<string, bool> files)
    {
        var (problem, isFatal) = Check(path);
        files[path] = problem == null;
        return (problem, isFatal);
    }

    private (string? Problem, bool IsFatal) Check(string path)
    {
        try
        {
            return project?.Find(path) switch
            {
                null => ($"There is no file \"{path}\" in the project.", false),
                { IsFolder: true } => ($"\"{path}\" is a folder.", true),
                _ => (null, false)
            };
        }
        catch (LevelEditException exception)
        {
            return (exception.Message, exception.Code != "other_capitals");
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Changing them
    // ---------------------------------------------------------------------------------------------------------

    public MaterialChange? Make(IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<string, string>>> materials, string by, IList<string>? refused = null)
    {
        ArgumentNullException.ThrowIfNull(materials);
        return Commit(() =>
        {
            var parts = new MaterialParts();
            var files = new SortedDictionary<string, (byte[]?, byte[]?)>(StringComparer.Ordinal);
            foreach (var (name, values) in materials)
            {
                try
                {
                    CheckName(name);
                    var path = MaterialFiles.PathFor(name);
                    if (Project.Find(path) != null || Project.Find(MaterialFiles.ScriptFor(name)) != null)
                    {
                        throw new LevelEditException("material_exists", $"There is a material \"{name}\" already.", "material-set changes it.");
                    }

                    var content = MaterialText.Write(With(name, PropertyMap.Empty, values, parts));
                    CheckFits(path, content);
                    Project.Write(path, content);
                    files.Add(path, (null, content));
                }
                catch (LevelEditException exception) when (refused != null)
                {
                    refused.Add(exception.Message);
                }
                catch (LevelEditException)
                {
                    TakeBack(files);
                    throw;
                }
            }

            return files.Count == 0 ? null : Keep(files, what => $"{by} made {what}.");
        });
    }

    public MaterialChange? Set(string name, IReadOnlyList<KeyValuePair<string, string>> values, string by)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Commit(() =>
        {
            var (path, before, texts) = Current(name);
            var after = With(name, texts, values, new MaterialParts());
            return after.Equals(texts) ? null
                : Write(path, before, MaterialText.Write(after), what => $"{by} changed {what}: {string.Join(", ", values.Select(value => value.Key).Take(4))}{(values.Count > 4 ? ", …" : "")}.");
        });
    }

    public MaterialChange RemovePart(string name, string part, string by)
    {
        ArgumentNullException.ThrowIfNull(part);
        return Commit(() =>
        {
            var (path, before, texts) = Current(name);
            return texts[part] == null
                ? throw new LevelEditException("unknown_part", $"The material \"{name}\" has no part \"{part}\".",
                    texts.Count == 0 ? "It has none." : $"It has: {string.Join(", ", texts.Select(item => item.Key))}.")
                : Write(path, before, MaterialText.Write(texts.Without(part)), what => $"{by} removed {part} from {what}.");
        })!;
    }

    public MaterialChange Delete(string name, string by)
    {
        return Commit(() =>
        {
            var gone = new Dictionary<string, (byte[]? Before, byte[]? After)>();
            try
            {
                foreach (var file in Existing(name))
                {
                    CheckSize(file); // It is kept in memory to bring it back.
                    var before = Project.Read(file.Path);
                    Project.Delete(file.Path);
                    gone.Add(file.Path, (before, null));
                }
            }
            catch (LevelEditException)
            {
                TakeBack(gone);
                throw;
            }

            return Keep(gone, what => $"{by} deleted {what}.");
        })!;
    }

    public MaterialChange Undo(string by)
    {
        return Commit(() =>
        {
            if (Library.Steps.Count == 0)
            {
                throw new LevelEditException("nothing_to_undo", "There is no change of a material to take back.");
            }

            var step = Library.Steps[^1];
            foreach (var (path, (_, after)) in step.Files)
            {
                var file = Project.Find(path);
                if (file == null ? after != null : after == null || file.Size != after.Length || !Project.Read(path).AsSpan().SequenceEqual(after))
                {
                    Library.Steps.RemoveAt(Library.Steps.Count - 1);
                    throw new LevelEditException("changed_since", $"The change of {step.What} cannot be taken back: \"{path}\" was changed by something else since.",
                        "Nothing was changed. The change before it can be taken back now.");
                }
            }

            var done = new Dictionary<string, (byte[]? Before, byte[]? After)>();
            try
            {
                foreach (var (path, (before, after)) in step.Files)
                {
                    Put(path, before);
                    done.Add(path, (after, before));
                }
            }
            catch (LevelEditException)
            {
                TakeBack(done);
                throw;
            }

            Library.Steps.RemoveAt(Library.Steps.Count - 1);
            return new MaterialChange($"{by} took back the change of {step.What}.", NamesOf(step.Files.Keys), true);
        })!;
    }

    private IVirtualFileSystem Project => project ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IVirtualFileSystem)}, which no loaded module provides.");

    private MaterialChange? Commit(Func<MaterialChange?> change)
    {
        MaterialChange? done;
        lock (Library.Gate)
        {
            done = change();
            if (done != null)
            {
                Library.LastChange = done;
            }
        }

        // Outside of the lock, because a logger can call anything.
        if (done != null)
        {
            logger?.Information("[{0}] {1}", "Materials", done.IsUndo ? done.Text : $"{done.Text} The command material-undo takes it back.");
        }

        return done;
    }

    /// <summary>A file as it is at this moment, so that nothing somebody wrote just now is lost.</summary>
    /// <returns>No bytes when it is only a script and has no file yet.</returns>
    private (string Path, byte[]? Bytes, PropertyMap Parts) Current(string name)
    {
        if (Existing(name).FirstOrDefault(file => MaterialFiles.IsMaterial(file.Path)) is not { } file)
        {
            return (MaterialFiles.PathFor(name), null, PropertyMap.Empty);
        }

        CheckSize(file);
        var bytes = Project.Read(file.Path);
        try
        {
            return (file.Path, bytes, MaterialText.Read(file.Path, bytes));
        }
        catch (LevelEditException exception)
        {
            throw new LevelEditException(exception.Code, exception.Message, $"{exception.Hint} Correct it or delete it first, so that nothing in it is lost.".TrimStart());
        }
    }

    /// <summary>The files of a material: one, or two when there is a script beside it.</summary>
    private List<FileEntry> Existing(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        CheckName(name);
        List<FileEntry> files = [.. new[] { MaterialFiles.PathFor(name), MaterialFiles.ScriptFor(name) }.Select(Project.Find).OfType<FileEntry>().Where(file => !file.IsFolder)];
        return files.Count > 0 ? files
            : throw new LevelEditException("unknown_material", $"There is no material \"{name}\", or only its name is used and it has no file.",
                Library.Entries.IsEmpty ? "The project has none yet. material-make makes one."
                    : $"There are: {string.Join(", ", Library.Entries.Keys.Take(20))}{(Library.Entries.Count > 20 ? ", …" : "")}. material-make makes one.");
    }

    private static void CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > LongestName)
        {
            throw new LevelEditException("invalid_name", $"\"{(name.Length > LongestName ? name[..LongestName] + "…" : name)}\" cannot be the name of a file of a material.",
                $"It has 1 to {LongestName} characters, with no space at either end.");
        }
    }

    private static void CheckFits(string path, byte[] content)
    {
        if (content.Length > LargestFile)
        {
            throw new LevelEditException("too_large", $"\"{path}\" would be larger than {LargestFile / 1024} KB.");
        }
    }

    private PropertyMap With(string name, PropertyMap texts, IReadOnlyList<KeyValuePair<string, string>> values, MaterialParts parts)
    {
        var changes = values.Select(value =>
        {
            var words = value.Key.Split('.', 2);
            return words.Length == 1 && value.Value != ""
                ? throw new LevelEditException("invalid_value", $"\"{value.Key}\" is a part, not a value.", $"Write {value.Key}.name=value, or {value.Key} alone to add the part.")
                : (Part: words[0], Value: words.Length == 1 ? null : words[1], Text: value.Value);
        }).ToList();
        if (changes.Where(change => change.Value != null).GroupBy(change => (change.Part, change.Value)).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new LevelEditException("invalid_value", $"{twice.Key.Part}.{twice.Key.Value} was given twice.");
        }

        // First what the material looks like: that decides which script it has, and so which settings.
        foreach (var group in changes.GroupBy(change => change.Part).OrderBy(group => group.Key == MaterialSettings.Name))
        {
            if (group.Key == MaterialSettings.Name)
            {
                texts = texts.With(group.Key, WithSettings(name, texts, group.Where(change => change.Value != null).Select(change => (change.Value!, change.Text))));
                continue;
            }

            texts = texts.With(group.Key, parts.Change(group.Key, texts[group.Key],
                [.. group.Where(change => change.Value != null).Select(change => new KeyValuePair<string, string>(change.Value!, change.Text))], Check));
        }

        return texts;
    }

    /// <summary>The part with the settings. Only the script knows which there are, so they are checked with it.</summary>
    private string WithSettings(string name, PropertyMap texts, IEnumerable<(string Name, string Text)> changes)
    {
        var path = MaterialParts.ScriptIn(texts) ?? (Project.Find(MaterialFiles.ScriptFor(name)) != null ? MaterialFiles.ScriptFor(name)
            : throw new LevelEditException("no_script", $"The material \"{name}\" has no script, so it has no settings.", $"Set {MaterialSurface.Name}.script first, or write {MaterialFiles.ScriptFor(name)}."));
        var script = scripts == null ? null : ReadScript(path);
        var values = MaterialParts.SettingsIn(texts[MaterialSettings.Name]);
        foreach (var (setting, text) in changes)
        {
            if (text.Trim().Length == 0)
            {
                values.Remove(setting);
                continue;
            }

            var json = ScriptSettings.ToJson(text);
            if (script != null && ScriptSettings.ProblemWith(path, script, setting, json) is { } problem)
            {
                throw problem;
            }

            values[setting] = json;
        }

        return MaterialText.WritePart(values.OrderBy(value => value.Key, StringComparer.Ordinal));
    }

    private IReadOnlyList<ValueInfo> SettingsOf(string script)
    {
        try
        {
            return scripts == null ? [] : ScriptSettings.Of(ReadScript(script));
        }
        catch (LevelEditException)
        {
            return []; // The script is not there or damaged, and that is said where it is compiled.
        }
    }

    private ScriptDocument ReadScript(string path)
    {
        return scripts!.Read(path, Project.Read(path));
    }

    private MaterialChange Write(string path, byte[]? before, byte[] after, Func<string, string> describe)
    {
        CheckFits(path, after);
        Project.Write(path, after);
        return Keep(new Dictionary<string, (byte[]?, byte[]?)> { [path] = (before, after) }, describe);
    }

    private void Put(string path, byte[]? content)
    {
        if (content != null)
        {
            Project.Write(path, content);
        }
        else
        {
            Project.Delete(path);
        }
    }

    // As far as it goes: the first mistake is the one to tell.
    private void TakeBack(IReadOnlyDictionary<string, (byte[]? Before, byte[]? After)> files)
    {
        foreach (var (path, (before, _)) in files)
        {
            try
            {
                Put(path, before);
            }
            catch (LevelEditException exception)
            {
                logger?.Warning("[{0}] {1}", "Materials", exception.Message);
            }
        }
    }

    private MaterialChange Keep(IReadOnlyDictionary<string, (byte[]? Before, byte[]? After)> files, Func<string, string> describe)
    {
        var names = NamesOf(files.Keys);
        var what = names is [var name] ? $"the material \"{name}\"" : $"{names.Count} materials ({string.Join(", ", names.Take(5))}{(names.Count > 5 ? ", …" : "")})";
        Library.Steps.Add(new MaterialStep(what, files));
        if (Library.Steps.Count > MostSteps)
        {
            Library.Steps.RemoveAt(0);
        }

        return new MaterialChange(describe(what), names, false);
    }

    private static IReadOnlyList<string> NamesOf(IEnumerable<string> paths)
    {
        return [.. paths.Select(path => MaterialFiles.NameOf(path)!).Distinct().Order(StringComparer.Ordinal)];
    }
}
