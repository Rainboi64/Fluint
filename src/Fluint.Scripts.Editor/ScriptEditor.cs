//
// ScriptEditor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Editor;

/// <summary>Reads and changes the files of scripts, and keeps their histories in <see cref="LevelWorkspace.Scripts" />.</summary>
public sealed class ScriptEditor(ModulePacket packet, LevelWorkspace workspace, IScriptFormat format, IScriptRunner runner, IRunPlayer? player = null, IVirtualFileSystem? project = null,
    ILocalizationManager? texts = null, ILogger? logger = null, IItemProperties? properties = null) : IScriptEditor
{
    private const int MostSteps = 200;
    private readonly ScriptGraphs _graphs = new(texts);
    private readonly InstancedView<object> _swaps = packet.ViewInstances(_ => new object());
    private KnownBoxes? _boxes;

    private ScriptDesk Desk => workspace.Scripts;
    private IVirtualFileSystem Project => project ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IVirtualFileSystem)}, which no loaded module provides.");

    private IReadOnlyList<ScriptBoxInfo> Boxes
    {
        get
        {
            var (revision, swaps) = (project?.Revision ?? 0, _swaps.Value);
            if (_boxes is not { } known || known.Revision != revision || !ReferenceEquals(known.Swaps, swaps))
            {
                _boxes = known = new KnownBoxes(revision, swaps, runner.GetBoxes());
            }

            return known.Boxes;
        }
    }

    public ScriptDrawing Look(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        bool hasChanged;
        ScriptDrawing drawing;
        lock (Desk.Gate)
        {
            drawing = Follow(path, false, out hasChanged).Drawing;
        }

        if (hasChanged)
        {
            Tell($"\"{path}\" was changed outside of Fluint.");
            PassOn(path);
        }

        return drawing;
    }

    public ScriptDrawing Change(string path, IReadOnlyList<ScriptChange> changes, string by, string? label = null, string? stroke = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(by);
        ScriptDrawing drawing;
        ScriptEditStep step;
        ScriptEdits edits;
        var onlyPlaces = changes.All(change => change is MoveScriptBox or TidyScript or AddScriptNote or SetScriptNote or RemoveScriptNote);
        lock (Desk.Gate)
        {
            var open = Whole(path);
            var before = open.Drawing.Script;
            edits = new ScriptEdits(path, open.Drawing, Boxes, runner, format, _graphs);
            var after = changes.Aggregate(before, edits.Apply);
            if (Same(before, after))
            {
                return open.Drawing;
            }

            step = new ScriptEditStep(new ScriptStepInfo(label ?? ScriptLabels.Of(changes), by, DateTime.UtcNow), before, after, open.Bytes, stroke);
            var isSameStroke = stroke != null && open.Undo.LastOrDefault() is { } last && last.Stroke == stroke && last.Info.By == by;
            Write(path, open, format.Write(after), before, () =>
            {
                if (isSameStroke)
                {
                    step = step with { Before = open.Undo[^1].Before, BytesBefore = open.Undo[^1].BytesBefore };
                    open.Undo.RemoveAt(open.Undo.Count - 1);
                }

                if (!Same(step.Before, step.After))
                {
                    Keep(open, step);
                }
            }, onlyPlaces);
            drawing = open.Drawing;
        }

        if (stroke == null)
        {
            Tell($"{by}: {step.Info.Label} in \"{path}\".");
        }

        if (!onlyPlaces)
        {
            PassOn(path);
        }

        foreach (var rename in edits.Elsewhere)
        {
            Follow(rename, by);
        }

        return drawing;
    }

    public ScriptDrawing Undo(string path, string by)
    {
        return Travel(path, by, open => open.Undo, open => open.Redo, step => step.BytesBefore, "take back", "took back");
    }

    public ScriptDrawing Redo(string path, string by)
    {
        return Travel(path, by, open => open.Redo, open => open.Undo, step => format.Write(step.After), "do again", "did again");
    }

    public ScriptDrawing Make(string path, string by)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!ScriptFiles.IsScript(path) || string.IsNullOrWhiteSpace(ScriptFiles.TitleOf(path)))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" cannot be the path of a script.", $"It ends in {ScriptFiles.Extension}, such as \"scripts/life.script\".");
        }

        if (Project.Find(path) != null)
        {
            throw new LevelEditException("already_exists", $"There is a file \"{path}\" already.", "Choose another name.");
        }

        Project.Write(path, format.Write(new ScriptDocument()));
        lock (Desk.Gate)
        {
            Desk.Files.Remove(path); // The history of one that had this path before does not belong to it.
        }

        Tell($"{by} made \"{path}\".");
        return Look(path);
    }

    public NodeGraph Graph(ScriptDrawing drawing, string function)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(function);
        return _graphs.Of(drawing, function, WhyNot);
    }

    public string? WhyNot(ScriptDrawing drawing, string function, NodeEnd from, NodeEnd to)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(function);
        var problem = new ScriptEdits(drawing.Path, drawing, Boxes, runner, format, _graphs).WhyNot(drawing.Script, function, ScriptEdits.WireOf(from, to));
        return problem == null ? null : $"{problem.Message} {problem.Hint}".TrimEnd();
    }

    public IReadOnlyList<ScriptChoice> Choices(ScriptDrawing drawing, string function, NodeEnd? pulled = null)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(function);
        return new ScriptChoices(texts, runner, workspace, properties).Of(drawing, function, Boxes, pulled);
    }

    /// <summary>What is known about a script, after a look at its file.</summary>
    /// <param name="path">Which one.</param>
    /// <param name="isSure">Look also when nothing seems to have changed, because it will be written now.</param>
    /// <param name="hasChanged">Whether somebody else has changed the script.</param>
    private OpenScript Follow(string path, bool isSure, out bool hasChanged)
    {
        hasChanged = false;
        var (revision, boxes) = (project?.Revision ?? 0, Boxes);
        if (!Desk.Files.TryGetValue(path, out var open))
        {
            var bytes = ReadFile(path);
            var script = format.Read(path, bytes);
            open = new OpenScript { Bytes = bytes, Drawing = Draw(path, 1, script, null, null), SeenProject = revision, SeenBoxes = new WeakReference(boxes) };
            Desk.Files.Add(path, open);
            return open;
        }

        if (!isSure && open.SeenProject == revision && ReferenceEquals(open.SeenBoxes?.Target, boxes))
        {
            return open;
        }

        var drawing = open.Drawing;
        var before = drawing.Script;
        try
        {
            var bytes = ReadFile(path);
            if (drawing.Damage != null || !bytes.AsSpan().SequenceEqual(open.Bytes))
            {
                var script = format.Read(path, bytes);
                if (!Same(script, drawing.Script))
                {
                    Keep(open, new ScriptEditStep(new ScriptStepInfo("Changed outside", ScriptDesk.Outside, DateTime.UtcNow), drawing.Script, script, open.Bytes));
                    hasChanged = true;
                }

                open.Bytes = bytes;
                drawing = drawing with { Script = script, Damage = null };
            }
        }
        catch (LevelEditException exception)
        {
            drawing = drawing with { Damage = $"{exception.Message} {exception.Hint}".TrimEnd() };
        }

        // Another file can have a function that is used here, so the check is done again.
        var isSameScript = !hasChanged && drawing.Damage == open.Drawing.Damage;
        if (!isSameScript || open.SeenProject != revision || !ReferenceEquals(open.SeenBoxes?.Target, boxes))
        {
            var next = Draw(path, drawing.Version + 1, drawing.Script, drawing.Damage, open) with { Touched = hasChanged ? Touched(before, drawing.Script) : open.Drawing.Touched };
            if (!isSameScript || !SameReading(next.Reading, open.Drawing.Reading))
            {
                open.Drawing = next;
            }
        }

        (open.SeenProject, open.SeenBoxes) = (revision, new WeakReference(boxes));
        return open;
    }

    private static bool SameReading(ScriptReading a, ScriptReading b)
    {
        return a.Problems.SequenceEqual(b.Problems) && a.Boxes.Count == b.Boxes.Count && a.Boxes.All(pair => b.Boxes.TryGetValue(pair.Key, out var other)
            && pair.Value.Acts == other.Acts && pair.Value.Begins == other.Begins && pair.Value.Then.SequenceEqual(other.Then) && pair.Value.Outputs.SequenceEqual(other.Outputs)
            && pair.Value.Inputs.Count == other.Inputs.Count && pair.Value.Inputs.Zip(other.Inputs).All(both => both.First with { Choices = null } == both.Second with { Choices = null }));
    }

    private byte[] ReadFile(string path)
    {
        if (!ScriptFiles.IsScript(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {ScriptFiles.Extension}.", "A script is a file like \"scripts/life.script\".");
        }

        return Project.Find(path) is { IsFolder: false } ? Project.Read(path)
            : throw new LevelEditException("no_file", $"There is no script \"{path}\".", "script-new makes one.");
    }

    private ScriptDrawing Draw(string path, long version, ScriptDocument script, string? damage, OpenScript? open, ScriptReading? reading = null)
    {
        return new ScriptDrawing(path, version, script, reading ?? runner.Read(path, script))
        {
            Damage = damage, Undo = (open?.Undo ?? []).Select(step => step.Info).ToArray(), Redo = (open?.Redo ?? []).Select(step => step.Info).ToArray()
        };
    }

    private ScriptDrawing Travel(string path, string by, Func<OpenScript, List<ScriptEditStep>> from, Func<OpenScript, List<ScriptEditStep>> to, Func<ScriptEditStep, byte[]> target, string verb, string past)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(by);
        ScriptDrawing drawing;
        ScriptEditStep step;
        lock (Desk.Gate)
        {
            var open = Whole(path);
            if (from(open).Count == 0)
            {
                throw new LevelEditException("nothing_to_undo", $"There is no change of \"{path}\" to {verb}.");
            }

            step = from(open)[^1];
            Write(path, open, target(step), open.Drawing.Script, () =>
            {
                from(open).RemoveAt(from(open).Count - 1);
                to(open).Add(step with { Stroke = null });
            }, false);
            drawing = open.Drawing;
        }

        Tell($"{by} {past}: {step.Info.Label} in \"{path}\".");
        PassOn(path);
        return drawing;
    }

    /// <summary>The script as it is in the file at this moment, so that nothing somebody wrote just now is lost.</summary>
    private OpenScript Whole(string path)
    {
        var open = Follow(path, true, out _);
        return open.Drawing.Damage is { } damage
            ? throw new LevelEditException("damaged_file", $"\"{path}\" cannot be changed now, so that nothing in it is lost. {damage}")
            : open;
    }

    private void Write(string path, OpenScript open, byte[] bytes, ScriptDocument before, Action keep, bool onlyPlaces)
    {
        var script = format.Read(path, bytes); // Whatever the format does not accept must not get into a file.
        Project.Write(path, bytes);
        open.Bytes = bytes;
        keep();
        open.Drawing = Draw(path, open.Drawing.Version + 1, script, null, open, onlyPlaces ? open.Drawing.Reading : null) with { Touched = Touched(before, script) };
    }

    private static ImmutableHashSet<string> Touched(ScriptDocument before, ScriptDocument after)
    {
        var known = before.Boxes.ToDictionary(box => (box.In, box.Name));
        return [.. after.Boxes.Where(box => !known.TryGetValue((box.In, box.Name), out var old) || !Same(old, box)).Select(box => ScriptReading.LabelOf(box.In, box.Name))];
    }

    private static bool Same(ScriptBox a, ScriptBox b)
    {
        return a.Kind == b.Kind && a.Position == b.Position && a.Set.Equals(b.Set) && a.From.SequenceEqual(b.From) && a.Then.SequenceEqual(b.Then);
    }

    private static void Keep(OpenScript open, ScriptEditStep step)
    {
        open.Undo.Add(step);
        open.Redo.Clear();
        if (open.Undo.Count > MostSteps)
        {
            open.Undo.RemoveAt(0);
        }
    }

    private bool Same(ScriptDocument a, ScriptDocument b)
    {
        return ReferenceEquals(a, b) || format.Write(a).AsSpan().SequenceEqual(format.Write(b));
    }

    private void Tell(string text)
    {
        logger?.Information("[{0}] {1}", "Scripts", text);
    }

    /// <summary>Takes a new name of a function over into the scripts that call it. Each of them gets a step of its own.</summary>
    private void Follow(RenamedElsewhere rename, string by)
    {
        foreach (var file in ScriptFiles.In(Project).Where(file => !string.Equals(file.Path, rename.Path, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            try
            {
                if (format.Read(file.Path, ReadFile(file.Path)).Boxes.Any(box => string.Equals(box.Kind, rename.Kind, StringComparison.OrdinalIgnoreCase)))
                {
                    Change(file.Path, [rename], by, rename.Label);
                }
            }
            catch (LevelEditException exception)
            {
                Tell($"\"{file.Path}\" still has the old name of a function of \"{rename.Path}\": {exception.Message}");
            }
        }
    }

    /// <summary>Gives the new rules to every run that uses the script. They count from its next moment on.</summary>
    private void PassOn(string path)
    {
        foreach (var level in workspace.Documents.ToArray())
        {
            foreach (var status in player?.GetAll(new RunTarget(level, Kind: "script")).Where(status => !status.HasEnded && IsIn(path, status.Path)).ToList() ?? [])
            {
                var run = new RunTarget(level, status.Name, "script");
                if (player!.SourceOf(run) is not { IsUnsaved: false })
                {
                    continue;
                }

                try
                {
                    runner.Change(run);
                }
                catch (LevelEditException exception)
                {
                    Tell($"\"{status.Name}\" goes on as it was: {exception.Message}");
                }
            }
        }
    }

    private bool IsIn(string path, string outer)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { outer };
        var open = new Queue<string>([outer]);
        while (open.TryDequeue(out var next))
        {
            if (string.Equals(next, path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            try
            {
                foreach (var box in format.Read(next, ReadFile(next)).Boxes)
                {
                    if (ScriptFiles.IsFunctionElsewhere(box.Kind, out var other, out _) && seen.Add(other))
                    {
                        open.Enqueue(other);
                    }
                }
            }
            catch (LevelEditException)
            {
                // Then it uses nothing that could be found.
            }
        }

        return false;
    }

    private sealed record KnownBoxes(long Revision, object Swaps, IReadOnlyList<ScriptBoxInfo> Boxes);
}

/// <summary>A function of another script has another name now, or one of its pins has. Not for JSON.</summary>
/// <param name="Path">The script with the function.</param>
/// <param name="Kind">What the boxes that call it are.</param>
/// <param name="To">What they are from now on.</param>
/// <param name="Pin">The old and the new name of a pin, or null.</param>
internal sealed record RenamedElsewhere(string Path, string Kind, string To, (string From, string To)? Pin) : ScriptChange
{
    public string Label => Pin is { } pin ? $"Rename \"{pin.From}\" to \"{pin.To}\"" : $"Rename \"{Kind}\" to \"{To}\"";
}
