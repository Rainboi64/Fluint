//
// MaterialCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Materials;

/// <summary>Turns one script and the settings of one material into what draws it. Many threads can use it at once.</summary>
internal sealed class MaterialCompiler(IVirtualFileSystem project, IScriptFormat format, IScriptChecker checker, IScriptShaders shaders, IScriptSurfaces surfaces, IMaterialImages? images)
{
    // Of each way that a face can look, for what a material looks like on the whole.
    private const int PointsOfAverage = 196;

    private static readonly Vector3[] Ways = [Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX];

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Shared> _shared = new(StringComparer.Ordinal);

    /// <summary>Checks and writes every script again.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _shared.Clear();
        }
    }

    /// <summary>A fingerprint of everything that decides what comes out, and the scripts that were read for it.</summary>
    /// <exception cref="LevelEditException">A script is not there, or damaged.</exception>
    private (string Key, Sources Sources) KeyOf(string path, PropertyMap settings)
    {
        var scripts = new Dictionary<string, ScriptDocument>(StringComparer.Ordinal);
        var text = new StringBuilder();
        Add(path);
        var sources = new Sources(Fingerprint(text.ToString()), scripts);
        text.Append('\n').AppendJoin('\n', settings.Select(setting => $"{setting.Key}={setting.Value}"));
        foreach (var file in scripts.Values.SelectMany(script => script.Boxes).Where(box => box.Kind == Image).Select(box => box.Set["file"]).OfType<string>().Distinct())
        {
            var found = ScriptTypes.Read(ScriptTypes.Text, file) is string { Length: > 0 } picture ? project.Find(picture) : null;
            text.Append($"\n{file} {found?.Size} {found?.Changed.Ticks}");
        }

        return (Fingerprint(text.ToString()), sources);

        void Add(string script)
        {
            if (scripts.ContainsKey(script))
            {
                return;
            }

            var bytes = Read(script);
            var document = format.Read(script, bytes);
            scripts.Add(script, document);
            text.Append($"\n{script} {Convert.ToHexString(SHA256.HashData(bytes))}");
            foreach (var other in document.Boxes.Select(box => ScriptFiles.IsFunctionElsewhere(box.Kind, out var elsewhere, out _) ? elsewhere : null).OfType<string>().Where(other => project.Find(other) != null))
            {
                Add(other);
            }
        }
    }

    /// <summary>Everything from the files to what draws it, in pieces that are each short enough for the time between two pictures.</summary>
    /// <param name="attempt">Gets what is known after every piece, so that it is there when a later one throws.</param>
    /// <param name="path">The script.</param>
    /// <param name="settings">What the material changes of it.</param>
    /// <param name="known">The fingerprint of what is there already. When it is still the same, nothing is made.</param>
    /// <exception cref="LevelEditException">A script is not there, or damaged.</exception>
    public IEnumerable<Attempt?> Make(Attempt attempt, string path, PropertyMap settings, string known)
    {
        (attempt.Key, var sources) = KeyOf(path, settings);
        if (attempt.Key == known)
        {
            yield return attempt;
            yield break;
        }

        yield return null;
        var shared = CheckedOnce(path, sources);
        attempt.Problems = shared.Problems;
        yield return null;
        WriteOnce(shared);
        var found = shared.Problems.ToList();
        attempt.Problems = found;
        if (shared.Script == null || shared.Shader == null)
        {
            yield return attempt;
            yield break;
        }

        yield return null;
        var used = PropertyMap.Empty;
        foreach (var (name, json) in settings)
        {
            if (ScriptSettings.ProblemWith(path, sources.Scripts[path], name, json) is { } problem)
            {
                found.Add(new ScriptProblem("", $"{problem.Message} Its default is used.", problem.Hint));
                continue;
            }

            used = used.With(name, json);
        }

        foreach (var picture in shared.Shader.Images)
        {
            if (images?.LoadPicture(picture) is { Pixels: null, Problem: { } problem })
            {
                found.Add(new ScriptProblem("", problem.Replace("The colour is shown instead.", "It is white instead.")));
            }
        }

        var looks = surfaces.Compile(shared.Script, used, picture => images?.LoadPicture(picture).Pixels);
        yield return null;
        var values = shared.Shader.Settings.Select(setting => used[setting.Name] is { } json && ScriptTypes.Read(setting.Type, json) is { } value ? ScriptSurfaces.ToShader(value) : setting.Default);
        attempt.Result = new Result(new MaterialScript(path, shared.Shader, [.. values], Average(path, shared.Shader, looks)), looks);
        yield return attempt;
    }

    /// <summary>The same script in many materials is checked once.</summary>
    private Shared CheckedOnce(string path, Sources sources)
    {
        var (key, scripts) = sources;
        lock (_gate)
        {
            if (_shared.TryGetValue(path, out var known) && known.Key == key)
            {
                return known;
            }

            var script = checker.Check(path, scripts[path], other => scripts.GetValueOrDefault(other) ?? format.Read(other, Read(other)), out var problems);
            if (script is { Surface: < 0 })
            {
                (script, problems) = (null, [new ScriptProblem("", "It is no material, because it has no surface.", $"Add a box \"{ScriptKinds.Surface}\", or keep it outside of the folder {MaterialFiles.Folder}.")]);
            }

            return _shared[path] = new Shared(key, script) { Problems = problems.ToArray() };
        }
    }

    /// <summary>And its shader is written once.</summary>
    private void WriteOnce(Shared shared)
    {
        lock (_gate)
        {
            if (shared is { Script: { } script, IsWritten: false })
            {
                shared.Shader = shaders.Compile(script, out var others);
                (shared.Problems, shared.IsWritten) = ([.. others, .. shared.Problems], true);
            }
        }
    }

    private byte[] Read(string path)
    {
        return project.Find(path) is { IsFolder: false } ? project.Read(path) : throw new LevelEditException("no_file", $"There is no script \"{path}\".", "Write it with file-write, or name another one in surface.script.");
    }

    // Looks at a part of a floor and of two walls, a few metres large.
    private static MaterialSurface Average(string path, ScriptShader shader, ScriptLooks looks)
    {
        const float size = 4;
        var points = new ScriptPoint[Ways.Length * PointsOfAverage];
        for (var i = 0; i < points.Length; i++)
        {
            // Spread evenly, but in no rows that a pattern could have as well: the numbers are those of Roberts.
            var on = new Vector2((float)(i * 0.7548776662466927 % 1), (float)(i * 0.5698402909980532 % 1)) * size;
            var facing = Ways[i % Ways.Length];
            points[i] = new ScriptPoint(facing.Y > 0 ? new Vector3(on.X, 0, on.Y) : facing.Z > 0 ? new Vector3(on.X, on.Y, 0) : new Vector3(0, on.Y, on.X), on, facing);
        }

        var found = new ScriptLook[points.Length];
        looks(points, found);
        var color = new ScriptColor(found.Average(look => look.Color.Red), found.Average(look => look.Color.Green), found.Average(look => look.Color.Blue));
        return new MaterialSurface(null, color.ToMaterialColor(), Roughness: Mean(look => look.Roughness), Metalness: Mean(look => look.Metalness), Glow: Mean(look => look.Glow),
            // What may be see-through somewhere has to be drawn after what is not.
            Transparency: shader.IsSeeThrough ? Math.Max(Mean(look => look.Transparency), 0.004f) : 0, Script: path);

        float Mean(Func<ScriptLook, double> value)
        {
            return (float)found.Average(value);
        }
    }

    private static string Fingerprint(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static string Image => ScriptOperations.All.First(operation => operation.Operation == ScriptOperation.Image).Name;

    internal sealed record Result(MaterialScript Script, ScriptLooks Looks);

    /// <param name="Key">A fingerprint of the scripts alone.</param>
    /// <param name="Scripts">The script itself and those that it uses, by path.</param>
    internal sealed record Sources(string Key, Dictionary<string, ScriptDocument> Scripts);

    /// <summary>What came out so far.</summary>
    internal sealed class Attempt
    {
        /// <summary>The fingerprint of everything that decided it, or empty when not even that is known.</summary>
        public string Key = "";

        public IReadOnlyList<ScriptProblem> Problems = [];

        /// <summary>Null when there is an error, or nothing new.</summary>
        public Result? Result;
    }

    private sealed class Shared(string key, CheckedScript? script)
    {
        public bool IsWritten;

        public IReadOnlyList<ScriptProblem> Problems = [];

        public ScriptShader? Shader;

        public string Key => key;

        public CheckedScript? Script => script;
    }
}
