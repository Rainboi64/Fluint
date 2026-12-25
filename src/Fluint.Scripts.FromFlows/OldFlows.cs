//
// OldFlows.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.FromFlows;

/// <summary>Turns old flows into scripts, and what grew from them with it.</summary>
public sealed class OldFlows(IVirtualFileSystem project, IScriptFormat format, IScriptEditor scripts, LevelWorkspace workspace, ILevelEditor editor, ILevelDocuments documents) : IOldFlows
{
    private const string Note = "From a flow";

    public OldFlowResult Convert(string path, CommandCaller by)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(by);
        if (project.Find(path) is not { IsFolder: false })
        {
            throw new LevelEditException("no_file", $"There is no flow \"{path}\".", "Use files to see what is in the project.");
        }

        var users = UsersOf(path);
        var (script, problems) = Conversion.Of(path, project.Read(path), inner => project.Find(inner) is { IsFolder: false } ? project.Read(inner) : null,
            users.SelectMany(user => user.Things.Select(thing => thing.From)).Distinct());
        var beginning = $"It was {path}.";
        var (target, isThere) = PathFor(path, beginning);
        if (!isThere)
        {
            var text = string.Join('\n', [beginning, .. problems.Count == 0 ? ["All of it is here."] : problems.Select(problem => $"{problem.Box}: {problem.Message}")]);
            Write(target, script, text, by);
        }

        foreach (var user in users)
        {
            // The names of the pieces are the same, so what was changed by hand stays on them.
            var session = user.IsOpen ? workspace.SessionFor(user.Level, by) : LevelWorkspace.SessionFor(user.Level, by.ToString(), LevelUserKind.Console);
            var result = editor.ExecuteJson(session, LevelJson.Serialize(new { Op = "set_growth", Objects = user.Things.Select(thing => thing.Id.ToString()), Script = target }));
            if (!result.Ok)
            {
                problems = [.. problems, new OldFlowProblem("", $"{user.Name} still has the flow: {result.Error?.Message}")];
            }
            else if (!user.IsOpen)
            {
                documents.Save(user.Level);
            }
        }

        return new OldFlowResult(path, target, problems, [.. users.Select(user => user.Name)], [.. users.Where(user => user.IsOpen).Select(user => user.Name)]) { IsNew = !isThere };
    }

    private void Write(string target, ScriptDocument script, string text, CommandCaller by)
    {
        project.Write(target, format.Write(script));
        var tidy = scripts.Change(target, [new TidyScript(), .. script.Functions.Select(function => new TidyScript(function.Name))], by.ToString(), "Made of a flow");

        // Above the drawing, so that it covers nothing.
        var left = tidy.Script.Boxes.Where(box => box.In.Length == 0).Select(box => box.Position.X).DefaultIfEmpty(0).Min();
        var top = tidy.Script.Boxes.Where(box => box.In.Length == 0).Select(box => box.Position.Y).DefaultIfEmpty(0).Min();
        var lines = text.Split('\n').Sum(line => 1 + line.Length / 80);
        var size = new Vector2(560, 50 + 20 * lines);
        scripts.Change(target, [new AddScriptNote(text, new Vector2(left, top - size.Y - 40), size, Note)], by.ToString(), "Said what it was");
    }

    /// <summary>Where the script goes: the place of the flow, but among the scripts. One that somebody else made is never replaced.</summary>
    private (string Path, bool IsThere) PathFor(string flow, string beginning)
    {
        var name = flow[..^OldFlowFiles.Extension.Length];
        name = name.StartsWith(OldFlowFiles.Folder + "/", StringComparison.Ordinal) ? $"{ScriptFiles.Folder}/{name[(OldFlowFiles.Folder.Length + 1)..]}" : name;
        for (var number = 1;; number++)
        {
            var path = $"{name}{(number == 1 ? "" : $"-{number}")}{ScriptFiles.Extension}";
            if (project.Find(path) == null)
            {
                return (path, false);
            }

            if (IsMadeOf(path, beginning))
            {
                return (path, true);
            }
        }
    }

    private bool IsMadeOf(string path, string beginning)
    {
        try
        {
            return format.Read(path, project.Read(path)).Notes.Any(note => note.Text.Split('\n')[0] == beginning);
        }
        catch (LevelEditException)
        {
            return false; // Whatever it is, it is not ours.
        }
    }

    private sealed record User(string Name, LevelDocument Level, bool IsOpen, IReadOnlyList<(StableId Id, StrokeKind From)> Things);

    /// <summary>The levels and prefabs with something that grows from it: the open ones, and the files of the others.</summary>
    private List<User> UsersOf(string flow)
    {
        var users = workspace.Documents.Select(level => new User(level.Path ?? "A level that was never saved", level, true, ThingsIn(level, flow))).ToList();
        foreach (var file in LevelFiles.Everywhere(project).Select(file => file.Path).Where(file => workspace.Documents.TrueForAll(level => level.Path != file)))
        {
            try
            {
                var level = documents.Open(file);
                users.Add(new User(file, level, false, ThingsIn(level, flow)));
            }
            catch (LevelEditException)
            {
                // It is damaged. When it can be read again, the check of the level says what to do.
            }
        }

        return users.FindAll(user => user.Things.Count > 0);
    }

    private static List<(StableId Id, StrokeKind From)> ThingsIn(LevelDocument level, string flow)
    {
        var found = new List<(StableId, StrokeKind)>();
        foreach (var row in level.Registry.View<Grown>())
        {
            if (row.Item1.Script == flow)
            {
                found.Add((level.IdOf(row.Entity), level.Registry.TryGet<GrownFrom>(row.Entity, out var from) ? from.Kind : StrokeKind.Point));
            }
        }

        return found;
    }
}
