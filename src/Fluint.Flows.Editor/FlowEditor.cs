//
// FlowEditor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Flows.Editor;

/// <summary>Reads and changes the files of flows, and keeps their histories in <see cref="LevelWorkspace.Flows" />.</summary>
public sealed class FlowEditor(ModulePacket packet, LevelWorkspace workspace, IFlowFormat format, IFlowRunner runner, IVirtualFileSystem? project = null, ILogger? logger = null)
    : IFlowEditor
{
    private const int MostSteps = 200;

    // Another object after every module swap. The boxes themselves are not kept.
    private readonly InstancedView<object> _swaps = packet.ViewInstances(_ => new object());
    private KnownNodes? _nodes;

    private FlowDesk Desk => workspace.Flows;

    private IVirtualFileSystem Project => project ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IVirtualFileSystem)}, which no loaded module provides.");

    public IReadOnlyDictionary<string, FlowNodeInfo> Nodes
    {
        get
        {
            // The revision first: what changes while the files are read is seen the next time.
            var (revision, swaps) = (project?.Revision ?? 0, _swaps.Value);
            if (_nodes is not { } known || known.Revision != revision || !ReferenceEquals(known.Swaps, swaps))
            {
                _nodes = known = new KnownNodes(revision, swaps, runner.GetNodes().ToDictionary(node => node.Name, StringComparer.Ordinal));
            }

            return known.Nodes;
        }
    }

    public FlowDrawing Look(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        bool hasChanged;
        FlowDrawing drawing;
        lock (Desk.Gate)
        {
            drawing = Follow(path, false, out hasChanged).Drawing;
        }

        if (hasChanged)
        {
            Tell($"\"{path}\" was changed outside of Fluint.", path);
        }

        return drawing;
    }

    public FlowDrawing Change(string path, IReadOnlyList<FlowChange> changes, string by, string? label = null, string? stroke = null)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return Commit(path, by, open =>
        {
            var before = open.Drawing.Flow;

            // As soon as one box has a place, the others need theirs, or they would all jump into one corner.
            var after = changes.Any(change => change is MoveFlowBox or AddFlowBox) && !FlowLayout.HasPlaces(before) ? At(before, open.Drawing.Places) : before;
            var placed = after;
            var edits = new FlowEdits(path, Nodes, runner, format);
            after = changes.Aggregate(after, edits.Apply);
            return Same(placed, after) ? null
                : new FlowStep(new FlowStepInfo(label ?? FlowEdits.LabelOf(changes), by, DateTime.UtcNow), before, after, open.Bytes, stroke);
        }, changes.All(change => change is MoveFlowBox or TidyFlow));
    }

    public FlowDrawing Undo(string path, string by)
    {
        return Travel(path, by, open => open.Undo, open => open.Redo, step => step.BytesBefore, "take back", "took back");
    }

    public FlowDrawing Redo(string path, string by)
    {
        return Travel(path, by, open => open.Redo, open => open.Undo, step => format.Write(step.After), "do again", "did again");
    }

    public FlowDrawing Make(string path, string by)
    {
        Create(path, new FlowDocument());
        Tell($"{by} made \"{path}\".");
        return Look(path);
    }

    public FlowDrawing Gather(string path, IReadOnlyList<string> boxes, string into, string by)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        var made = false;
        var drawing = Commit(path, by, open =>
        {
            var before = open.Drawing.Flow;
            var (outer, inner) = Gathering.Split(At(before, open.Drawing.Places), boxes, into);
            Create(into, inner);
            made = true;
            return new FlowStep(new FlowStepInfo($"Make a box of {boxes.Count}", by, DateTime.UtcNow), before, outer, open.Bytes);
        }, false, () =>
        {
            // The outer flow could not be written, so nobody uses the new one.
            if (made)
            {
                Project.Delete(into);
            }
        });
        Tell($"{by} made \"{into}\" of {boxes.Count} boxes of \"{path}\".");
        return drawing;
    }

    public string? WhyNot(FlowDocument flow, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return FlowEdits.WhyNot(flow, Nodes, FlowEdits.EndOf(from, "out"), FlowEdits.EndOf(to, "in"))?.Message;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Following the file
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>What is known about a flow, after a look at its file.</summary>
    /// <param name="path">Which one.</param>
    /// <param name="isSure">Look also when nothing seems to have changed, because it will be written now.</param>
    /// <param name="hasChanged">Whether somebody else has changed the flow.</param>
    private OpenFlow Follow(string path, bool isSure, out bool hasChanged)
    {
        hasChanged = false;
        var (revision, nodes) = (project?.Revision ?? 0, Nodes);
        if (!Desk.Files.TryGetValue(path, out var open))
        {
            var bytes = ReadFile(path);
            var flow = format.Read(path, bytes);
            open = new OpenFlow { Bytes = bytes, Drawing = Draw(path, 1, flow, null, null), SeenProject = revision, SeenNodes = new WeakReference(nodes) };
            Desk.Files.Add(path, open);
            return open;
        }

        if (!isSure && open.SeenProject == revision && open.HasSeen(nodes))
        {
            return open;
        }

        var drawing = open.Drawing;
        try
        {
            var bytes = ReadFile(path);
            if (drawing.Damage != null || !bytes.AsSpan().SequenceEqual(open.Bytes))
            {
                var flow = format.Read(path, bytes);
                if (!Same(flow, drawing.Flow))
                {
                    Keep(open, new FlowStep(new FlowStepInfo("Changed outside", FlowDesk.Outside, DateTime.UtcNow), drawing.Flow, flow, open.Bytes));
                    hasChanged = true;
                }

                open.Bytes = bytes;
                drawing = drawing with { Flow = flow, Damage = null };
            }
        }
        catch (LevelEditException exception)
        {
            drawing = drawing with { Damage = $"{exception.Message} {exception.Hint}".TrimEnd() };
        }

        // Also when the file is the same: another flow inside of it, or a box, may have changed.
        var next = Draw(path, drawing.Version + 1, drawing.Flow, drawing.Damage, open);
        (open.SeenProject, open.SeenNodes) = (revision, new WeakReference(nodes));
        if (hasChanged || next.Damage != open.Drawing.Damage || !next.Problems.SequenceEqual(open.Drawing.Problems) || !SamePlaces(next.Places, open.Drawing.Places))
        {
            open.Drawing = next;
        }

        return open;
    }

    private static bool SamePlaces(IReadOnlyDictionary<string, Vector2> a, IReadOnlyDictionary<string, Vector2> b)
    {
        return a.Count == b.Count && a.All(place => b.TryGetValue(place.Key, out var other) && other == place.Value);
    }

    private byte[] ReadFile(string path)
    {
        if (!FlowFiles.IsFlow(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {FlowFiles.Extension}.", "A flow is a file like \"flows/life.flow\".");
        }

        return Project.Find(path) is { IsFolder: false } ? Project.Read(path)
            : throw new LevelEditException("no_file", $"There is no flow \"{path}\".", "flow-new makes one.");
    }

    private FlowDrawing Draw(string path, long version, FlowDocument flow, string? damage, OpenFlow? open, IReadOnlyList<ScriptProblem>? problems = null)
    {
        // Arrays, because the drawing outlives this module and the engine: the compiler gives [..] a type of the module it is in.
        return new FlowDrawing(path, version, flow, FlowLayout.Places(flow, Nodes), (problems ?? runner.Check(flow, path, false)).ToArray())
        {
            Damage = damage, Undo = (open?.Undo ?? []).Select(step => step.Info).ToArray(), Redo = (open?.Redo ?? []).Select(step => step.Info).ToArray()
        };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Changing it
    // ---------------------------------------------------------------------------------------------------------

    private FlowDrawing Commit(string path, string by, Func<OpenFlow, FlowStep?> change, bool onlyPlaces, Action? takeBack = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(by);
        FlowDrawing drawing;
        FlowStep? step;
        lock (Desk.Gate)
        {
            var open = Whole(path);
            try
            {
                step = change(open);
                if (step == null)
                {
                    return open.Drawing;
                }

                var isSameStroke = step.Stroke != null && open.Undo.LastOrDefault() is { } last && last.Stroke == step.Stroke && last.Info.By == by;
                Write(path, open, format.Write(step.After), () =>
                {
                    if (isSameStroke)
                    {
                        step = step with { Before = open.Undo[^1].Before, BytesBefore = open.Undo[^1].BytesBefore };
                        open.Undo.RemoveAt(open.Undo.Count - 1);
                    }

                    // A hand that comes back to where it began has done nothing.
                    if (!Same(step.Before, step.After))
                    {
                        Keep(open, step);
                    }
                }, onlyPlaces);
            }
            catch
            {
                takeBack?.Invoke();
                throw;
            }

            drawing = open.Drawing;
        }

        // A number that is dragged changes many times in a second.
        if (step.Stroke == null)
        {
            Tell($"{by}: {step.Info.Label} in \"{path}\".");
        }

        if (!onlyPlaces)
        {
            PassOn(path);
        }

        return drawing;
    }

    private FlowDrawing Travel(string path, string by, Func<OpenFlow, List<FlowStep>> from, Func<OpenFlow, List<FlowStep>> to, Func<FlowStep, byte[]> target, string verb, string past)
    {
        ArgumentNullException.ThrowIfNull(path);
        FlowDrawing drawing;
        FlowStep step;
        lock (Desk.Gate)
        {
            var open = Whole(path);
            if (from(open).Count == 0)
            {
                throw new LevelEditException("nothing_to_undo", $"There is no change of \"{path}\" to {verb}.");
            }

            step = from(open)[^1];
            Write(path, open, target(step), () =>
            {
                from(open).RemoveAt(from(open).Count - 1);
                to(open).Add(step with { Stroke = null });
            }, false);
            drawing = open.Drawing;
        }

        Tell($"{by} {past}: {step.Info.Label} in \"{path}\".", path);
        return drawing;
    }

    /// <summary>The flow as it is in the file at this moment, so that nothing somebody wrote just now is lost.</summary>
    private OpenFlow Whole(string path)
    {
        var open = Follow(path, true, out _);
        return open.Drawing.Damage is { } damage
            ? throw new LevelEditException("damaged_file", $"\"{path}\" cannot be changed now, so that nothing in it is lost. {damage}")
            : open;
    }

    private void Write(string path, OpenFlow open, byte[] bytes, Action keep, bool onlyPlaces)
    {
        var flow = format.Read(path, bytes); // Whatever the format does not accept must not get into a file.
        Project.Write(path, bytes);
        open.Bytes = bytes;
        keep();
        open.Drawing = Draw(path, open.Drawing.Version + 1, flow, null, open, onlyPlaces ? open.Drawing.Problems : null);
    }

    private void Create(string path, FlowDocument flow)
    {
        if (!FlowFiles.IsFlow(path) || string.IsNullOrWhiteSpace(FlowFiles.NameOf(path)))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" cannot be the path of a flow.", $"It ends in {FlowFiles.Extension}, such as \"flows/life.flow\".");
        }

        if (Project.Find(path) != null)
        {
            throw new LevelEditException("already_exists", $"There is a file \"{path}\" already.", "Choose another name.");
        }

        var bytes = format.Write(flow);
        format.Read(path, bytes);
        Project.Write(path, bytes);
        Desk.Files.Remove(path); // The history of one that had this path before does not belong to it.
    }

    private static void Keep(OpenFlow open, FlowStep step)
    {
        open.Undo.Add(step);
        open.Redo.Clear();
        if (open.Undo.Count > MostSteps)
        {
            open.Undo.RemoveAt(0);
        }
    }

    private bool Same(FlowDocument a, FlowDocument b)
    {
        return ReferenceEquals(a, b) || format.Write(a).AsSpan().SequenceEqual(format.Write(b));
    }

    private static FlowDocument At(FlowDocument flow, IReadOnlyDictionary<string, Vector2> places)
    {
        return flow with { Boxes = [.. flow.Boxes.Select(box => box with { Position = places[box.Name] })] };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Afterwards, and never while the lock is held: these call other modules
    // ---------------------------------------------------------------------------------------------------------

    private void Tell(string text, string? changed = null)
    {
        logger?.Information("[{0}] {1}", "Flows", text);
        if (changed != null)
        {
            PassOn(changed);
        }
    }

    /// <summary>Gives the new rules to every run that uses the flow. They count from its next tick on.</summary>
    private void PassOn(string path)
    {
        foreach (var level in workspace.Documents.ToArray())
        {
            foreach (var status in runner.GetAll(new RunTarget(level, Kind: "flow")).Where(status => !status.HasEnded && IsIn(path, status.Flow)))
            {
                try
                {
                    runner.Change(new RunTarget(level, status.Name));
                }
                catch (LevelEditException)
                {
                    // It ended in the meantime.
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
                foreach (var box in format.Read(next, ReadFile(next)).Boxes.Where(box => box.IsFlow && seen.Add(box.Node)))
                {
                    open.Enqueue(box.Node);
                }
            }
            catch (LevelEditException)
            {
                // The run says so itself when it reads the file.
            }
        }

        return false;
    }

    private sealed record KnownNodes(long Revision, object Swaps, IReadOnlyDictionary<string, FlowNodeInfo> Nodes);
}
