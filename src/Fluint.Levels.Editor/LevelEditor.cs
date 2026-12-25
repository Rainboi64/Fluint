//
// LevelEditor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Levels.Editor;

/// <summary>
///     Runs edits. It keeps no state of its own: documents, histories and open transactions are in the
///     <see cref="LevelSession" /> that every call brings along.
/// </summary>
/// <param name="queries">Describes the changed objects in results.</param>
/// <param name="packet">Only for looking up the operations at the moment they are used.</param>
/// <param name="prefabs">Keeps the content of copies up to date. Null when no loaded module does.</param>
/// <param name="dimensions">Knows what becomes of dimensions when something is deleted. Null when no loaded module does.</param>
public sealed class LevelEditor(ILevelQueries queries, ModulePacket packet, IPrefabs? prefabs = null, IDimensions? dimensions = null) : ILevelEditor
{
    // What a list of steps is called in the history.
    private const string Batch = "batch";

    public IReadOnlyList<OperationInfo> GetOperations()
    {
        return Operations().OrderBy(operation => operation.Name, StringComparer.Ordinal)
            .Select(OperationCatalogue.Describe).ToList();
    }

    public IReadOnlyList<Entity> Find(LevelSession session, params IReadOnlyList<string> references)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(references);
        return new EditContext(session, Operations, null, dimensions).FindAll(references);
    }

    public EditResult Execute(LevelSession session, object request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        var operation = OperationCatalogue.ByRequest(Operations(), request.GetType());
        return Run(session, operation.Name, context => Do(operation, request, context));
    }

    public EditResult ExecuteJson(LevelSession session, string json, string? label = null)
    {
        var step = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        return ExecuteJson(session, json, (user, name, edit) => Run(user, name, edit, step));
    }

    public EditResult Amend(LevelSession session, string json)
    {
        return ExecuteJson(session, json, RunInstead);
    }

    private EditResult ExecuteJson(LevelSession session, string json,
        Func<LevelSession, string, Action<IEditContext>, EditResult> run)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(json);

        var name = Batch;
        int? current = null;
        try
        {
            using var document = Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
            {
                var (operation, request) = OperationCatalogue.Read(Operations(), root);
                name = operation.Name;
                return run(session, name, context => Do(operation, request, context));
            }

            if (root.GetArrayLength() == 0)
            {
                throw new LevelEditException("invalid_json", "The list of steps is empty.");
            }

            return run(session, name, context =>
            {
                current = 0;
                foreach (var step in root.EnumerateArray())
                {
                    var (operation, request) = OperationCatalogue.Read(Operations(), step);
                    Do(operation, request, context);
                    current++;
                }
            });
        }
        catch (LevelEditException exception)
        {
            return Failure(LevelError.From(exception));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A bug in an operation, possibly one that somebody just wrote. Its changes were taken back; tell the
            // caller instead of taking the program down.
            return Failure(new LevelError("operation_failed", $"{exception.GetType().Name}: {exception.Message}",
                "This is a fault in the operation, not in the request. Nothing was changed."));
        }

        EditResult Failure(LevelError error)
        {
            return new EditResult
            {
                Ok = false, Operation = name, Error = error, FailedStep = current,
                InTransaction = session.History.Transaction != null
            };
        }
    }

    private static void Do(ILevelOperation operation, object request, IEditContext context)
    {
        if (operation.ReachesOutside && context.Document.IsCopy)
        {
            throw new LevelEditException("only_a_copy", $"{operation.Name} also changes something outside of the level, so it cannot be tried out on a copy.");
        }

        operation.Execute(request, context);
    }

    public EditResult Edit(LevelSession session, string label, Action<IEditContext> edit)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(edit);
        return Run(session, label, edit);
    }

    public void Begin(LevelSession session, string label, IReadOnlyList<StableId>? held = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        RequireNoTransaction(session);
        session.Document.Sharing?.RequireBuild(session);
        session.History.Transaction = new LevelTransaction(label) { Drag = Hold(session, label, held ?? []) };
    }

    public EditResult Commit(LevelSession session)
    {
        var transaction = RequireTransaction(session);
        session.History.Transaction = null;
        if (transaction.Refusal is { } refusal)
        {
            LetGo(session, transaction, null);
            return Report(session, transaction.Label, [], [refusal]);
        }

        var result = Remember(session, transaction.Label, transaction.Changes, [], out var step);
        LetGo(session, transaction, step == null ? null : new LevelHistoryMove([], null, session.History.Undo, step));
        return result;
    }

    public EditResult Rollback(LevelSession session, bool keepOpen = false)
    {
        var transaction = RequireTransaction(session);
        var (changes, kept) = transaction.Refusal is { } refusal
            ? ([], [refusal])
            : Record(session, () => TakeBack(session, transaction), true);
        Share(session, transaction.Label, changes, transaction.Drag);
        transaction.Changes.Clear();
        if (!keepOpen)
        {
            session.History.Transaction = null;
            LetGo(session, transaction, null);
        }

        return Report(session, "rollback", EntityChanges.Net(changes), kept);
    }

    public EditResult Undo(LevelSession session)
    {
        return Step(session, "undo", KeptVerb.Undo, session.History.Undo, session.History.Redo);
    }

    public EditResult Undo(LevelSession session, LevelUndoStep step)
    {
        // The same step object, not an equal one: two steps can have done the same.
        var index = session.History.Undo.FindLastIndex(own => ReferenceEquals(own, step));
        if (index < 0)
        {
            throw new LevelEditException("nothing_to_undo", $"\"{step.Label}\" cannot be taken back any more: it was undone already, or is too long ago.");
        }

        return Step(session, "undo", KeptVerb.Undo, session.History.Undo, session.History.Redo, index);
    }

    public EditResult Redo(LevelSession session)
    {
        return Step(session, "redo", KeptVerb.Redo, session.History.Redo, session.History.Undo);
    }

    private static JsonDocument Parse(string json)
    {
        try
        {
            return JsonDocument.Parse(json,
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException exception)
        {
            throw new LevelEditException("invalid_json", $"This is not JSON: {exception.Message}",
                "Expected {\"op\": \"...\", ...} or a list of those.");
        }
    }

    private static void RequireNoTransaction(LevelSession session)
    {
        if (session.History.Transaction is { } open)
        {
            throw new LevelEditException("transaction_open", $"The transaction \"{open.Label}\" is still open.",
                "Commit it or roll it back first.");
        }
    }

    private static LevelTransaction RequireTransaction(LevelSession session)
    {
        return session.History.Transaction
               ?? throw new LevelEditException("no_transaction", "No transaction is open.", "Begin one first.");
    }

    /// <summary>Runs code and collects the changes it makes. If it throws, the changes are taken back.</summary>
    /// <param name="session">Who does it.</param>
    /// <param name="action">What to do.</param>
    /// <param name="isTakingBack">Taking an open transaction back is always possible, also for somebody who may only look by now.</param>
    private static (Change[] Changes, T Value) Record<T>(LevelSession session, Func<T> action, bool isTakingBack = false)
    {
        var registry = session.Document.Registry;
        var sharing = isTakingBack ? null : session.Document.Sharing;
        sharing?.RequireBuild(session);
        // Attached only while this session's code runs, so changes always belong to the user who made them.
        using var recorder = new ChangeRecorder(registry);
        try
        {
            var value = action();
            sharing?.RequireFree(session.Document, recorder.Changes, session);
            return (recorder.Drain(), value);
        }
        catch
        {
            recorder.Dispose();
            for (var i = recorder.Changes.Count - 1; i >= 0; i--)
            {
                registry.Apply(recorder.Changes[i].Invert());
            }

            throw;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Shared levels. All of this does nothing while the level is not shared.
    // ---------------------------------------------------------------------------------------------------------

    private static LevelSharing? ActiveSharing(LevelSession session)
    {
        return session.Document.Sharing is { IsActive: true } sharing ? sharing : null;
    }

    /// <summary>Takes what is about to be dragged, all of it or nothing. Returns the number of the drag.</summary>
    private static long Hold(LevelSession session, string label, IReadOnlyList<StableId> held)
    {
        if (ActiveSharing(session) is not { } sharing)
        {
            return 0;
        }

        if (sharing.HoldInTheWay(session.Document, held, hold => ReferenceEquals(hold.Session, session)) is { } other)
        {
            throw sharing.Held(session.Document, other);
        }

        var drag = sharing.NextDrag();
        foreach (var id in held)
        {
            sharing.Hold(new LevelHold(id, sharing.Me, session.Kind == LevelUserKind.Agent, drag, session));
        }

        sharing.Outbox.Add(new LevelSharedEdit(LevelSharedEditKind.DragBegun, session, label) { Drag = drag, Held = [.. held] });
        return drag;
    }

    private static void LetGo(LevelSession session, LevelTransaction transaction, LevelHistoryMove? history)
    {
        if (ActiveSharing(session) is not { } sharing || transaction.Drag == 0)
        {
            return;
        }

        sharing.Release(hold => ReferenceEquals(hold.Session, session));
        sharing.Outbox.Add(new LevelSharedEdit(LevelSharedEditKind.DragEnded, session, transaction.Label) { Drag = transaction.Drag, History = history });
    }

    private static void Share(LevelSession session, string label, IReadOnlyList<Change> changes, long drag = 0, LevelHistoryMove? history = null)
    {
        if (changes.Count > 0)
        {
            ActiveSharing(session)?.Outbox.Add(new LevelSharedEdit(LevelSharedEditKind.Change, session, label) { Changes = changes, Drag = drag, History = history });
        }
    }

    // An object of a transaction that began without holding it may be in somebody else's hands by now. It stays there.
    private static List<string> TakeBack(LevelSession session, LevelTransaction transaction)
    {
        var notes = new KeptNotes(session, KeptVerb.TakeBack, transaction.Label);
        if (ActiveSharing(session) is not { Holds.Count: > 0 } sharing)
        {
            return ChangeSet.Revert(session, transaction.Changes, notes);
        }

        var held = EntityChanges.Group(transaction.Changes).Select(entity => (entity.Id, Hold: sharing.HoldAgainst(session.Document,
                transaction.Changes.Where(change => change.EntityId == entity.Id), hold => ReferenceEquals(hold.Session, session))))
            .Where(entry => entry.Hold != null).ToDictionary(entry => entry.Id, entry => entry.Hold!);
        var kept = ChangeSet.Revert(session, transaction.Changes.Where(change => !held.ContainsKey(change.EntityId)), notes);
        kept.AddRange(held.Values.Select(hold => sharing.Held(session.Document, hold).Message));
        return kept;
    }

    // Asked for on every call and never kept: operations can be added and replaced while the program runs.
    private List<ILevelOperation> Operations()
    {
        return packet.GetInstances<ILevelOperation>().ToList();
    }

    private EditResult Run(LevelSession session, string name, Action<IEditContext> edit, string? label = null)
    {
        if (session.History.Transaction is { Refusal: { } refusal })
        {
            throw new LevelEditException("refused", refusal, "Everything since the start was taken back.");
        }

        edit = WithinLimits(session.Document, edit);
        var context = new EditContext(session, Operations, null, dimensions);
        var (changes, _) = Record(session, () =>
        {
            edit(context);
            return true;
        });

        if (session.History.Transaction is not { } transaction)
        {
            var result = Remember(session, label ?? name, changes, context.Warnings, out var step) with { Operation = name };
            Share(session, label ?? name, changes, 0, new LevelHistoryMove([], null, session.History.Undo, step));
            return result;
        }

        transaction.Changes.AddRange(changes);
        Share(session, transaction.Label, changes, transaction.Drag);
        return Report(session, name, EntityChanges.Net(changes), context.Warnings);
    }

    private EditResult Remember(LevelSession session, string label, IEnumerable<Change> changes,
        IReadOnlyList<string> warnings, out LevelUndoStep? step)
    {
        var net = EntityChanges.Net(changes);
        step = net.Length > 0 ? new LevelUndoStep(label, net) : null;
        if (step != null)
        {
            Push(session.History.Undo, step);
            session.History.Redo.Clear();
        }

        return Report(session, label, net, warnings) with { Label = net.Length > 0 ? label : null };
    }

    /// <summary>Takes the newest step back and runs something else in its place, as if that had been done at once.</summary>
    private EditResult RunInstead(LevelSession session, string label, Action<IEditContext> edit)
    {
        RequireNoTransaction(session);
        edit = WithinLimits(session.Document, edit);
        var steps = session.History.Undo;
        if (steps.Count == 0)
        {
            throw new LevelEditException("nothing_to_amend", "There is no step to change.", "Only your own edits are in this list.");
        }

        var step = steps[^1];
        label = label == Batch ? step.Label : label; // A list says nothing about what it does.
        var context = new EditContext(session, Operations, step.Changes, dimensions);
        var (changes, _) = Record(session, () =>
        {
            var kept = ChangeSet.Revert(session, step.Changes, new KeptNotes(session, KeptVerb.Change, step.Label));
            if (kept.Count > 0)
            {
                throw new LevelEditException("changed_since", kept[0]);
            }

            edit(context);
            return true;
        });

        steps.RemoveAt(steps.Count - 1);
        var net = EntityChanges.Net(step.Changes.Concat(changes));
        var instead = net.Length > 0 ? new LevelUndoStep(label, net) : null;
        if (instead != null)
        {
            steps.Add(instead);
        }

        Share(session, label, changes, 0, new LevelHistoryMove(steps, step, steps, instead));
        session.History.Redo.Clear();
        return Report(session, label, EntityChanges.Net(changes), context.Warnings);
    }

    private EditResult Step(LevelSession session, string name, KeptVerb verb, List<LevelUndoStep> from, List<LevelUndoStep> to, int? at = null)
    {
        RequireNoTransaction(session);
        if (from.Count == 0)
        {
            throw new LevelEditException($"nothing_to_{name}", $"There is nothing to {name}.",
                "Only your own edits are in this list.");
        }

        var index = at ?? from.Count - 1;
        var step = from[index];
        var (changes, kept) = Record(session, () => ChangeSet.Revert(session, step.Changes, new KeptNotes(session, verb, step.Label)));
        from.RemoveAt(index);

        // What was really changed is what the opposite direction has to take back.
        var net = EntityChanges.Net(changes);
        var opposite = net.Length > 0 ? new LevelUndoStep(step.Label, net) : null;
        if (opposite != null)
        {
            Push(to, opposite);
        }

        Share(session, name, changes, 0, new LevelHistoryMove(from, step, to, opposite));

        return Report(session, name, net, kept) with { Label = step.Label };
    }

    /// <summary>
    ///     The edit, with what follows from it for things that grow on others, and refused when it places more copies than a level
    ///     can show. Copies that were too many before do not matter.
    /// </summary>
    private Action<IEditContext> WithinLimits(LevelDocument document, Action<IEditContext> edit)
    {
        prefabs?.Update(document);
        var before = document.Prefabs.Excess;
        return context =>
        {
            using (var recorder = new ChangeRecorder(document.Registry))
            {
                edit(context);
                GrownOnStep.Finish(context, recorder.Drain());
            }

            prefabs?.Update(document);
            if (document.Prefabs.Excess.Values.FirstOrDefault(_ => document.Prefabs.Excess.Count > before.Count) is { } reason)
            {
                throw new LevelEditException("too_many_objects", reason, "Place fewer copies, or make the prefab simpler.");
            }
        };
    }

    private static void Push(List<LevelUndoStep> steps, LevelUndoStep step)
    {
        steps.Add(step);
        if (steps.Count > LevelHistory.Capacity)
        {
            steps.RemoveAt(0);
        }
    }

    private EditResult Report(LevelSession session, string label, IReadOnlyList<Change> net,
        IReadOnlyList<string> warnings)
    {
        var document = session.Document;
        prefabs?.Update(document);
        var created = net.Where(change => change.Kind == ChangeKind.EntityCreated).Select(change => change.EntityId)
            .ToHashSet();
        var cells = CellsIn(net);
        created.ExceptWith(cells);
        var deleted = net.Where(change => change.Kind == ChangeKind.EntityDestroyed).Select(change => change.EntityId)
            .ToHashSet();
        deleted.ExceptWith(cells);
        var changed = net.Select(change => change.EntityId).Where(id => !cells.Contains(id)).Concat(ShapedIn(document, net)).Where(id => !created.Contains(id) && !deleted.Contains(id));

        var result = new EditResult
        {
            Ok = true,
            Operation = label,
            Created = Describe(created),
            Changed = Describe(changed.Distinct()),
            Deleted = net.Where(change => change.Kind == ChangeKind.ComponentRemoved
                                          && change.OldValue is ObjectName or MaterialLook or SharedValue or SharedGrid && deleted.Contains(change.EntityId))
                .Select(change => new LevelObjectName(change.EntityId,
                    change.OldValue switch
                    {
                        MaterialLook look => $"material {look.Material}",
                        SharedValue value => $"value {value.Name}",
                        SharedGrid grid => $"grid {grid.Name}",
                        _ => ((ObjectName)change.OldValue!).Value
                    }))
                .OrderBy(name => name.Id).ToList(),
            Warnings = warnings.ToList(),
            InTransaction = session.History.Transaction != null
        };
        ShowWork(session, result, net);
        return result;

        List<LevelObjectInfo> Describe(IEnumerable<StableId> ids)
        {
            return ids.Order().Select(id => document.Registry.TryGetEntity(id, out var entity)
                    ? queries.Describe(document, entity)
                    : null)
                .OfType<LevelObjectInfo>().ToList();
        }
    }

    // A stroke over a ground changes many tiles. Nobody knows those, but everybody knows the ground.
    private static HashSet<StableId> CellsIn(IReadOnlyList<Change> net)
    {
        return [.. net.Where(change => (change.OldValue ?? change.NewValue) is SharedCells).Select(change => change.EntityId)];
    }

    private static List<StableId> ShapedIn(LevelDocument document, IReadOnlyList<Change> net)
    {
        var values = net.Select(change => change.OldValue ?? change.NewValue).OfType<SharedCells>().Select(cells => cells.Value).ToHashSet();
        var shaped = new List<StableId>();
        if (values.Count == 0)
        {
            return shaped;
        }

        var seen = new HashSet<string>();
        foreach (var row in document.Registry.View<HeightSurface>())
        {
            if (values.Contains(row.Item1.Value))
            {
                seen.Add(row.Item1.Value);
                shaped.Add(document.IdOf(row.Entity));
            }
        }

        shaped.AddRange(document.Values.All.Values.Where(value => values.Contains(value.Value.Name) && !seen.Contains(value.Value.Name)).Select(value => document.IdOf(value.Entity)));
        return shaped;
    }

    // An agent has no hand to move its pointer with, so the pointer goes to what the agent does.
    private static void ShowWork(LevelSession session, EditResult result, IReadOnlyList<Change> net)
    {
        if (session.Kind != LevelUserKind.Agent || net.Count == 0)
        {
            return;
        }

        var place = Around(result.Created) ?? Around(result.Changed) ?? LevelBounds.Around(net.Where(change => change.Kind == ChangeKind.ComponentRemoved)
            .GroupBy(change => change.EntityId).SelectMany(PointsOf));
        session.Work.Change(result.Created.Concat(result.Changed).Select(info => info.Id), place?.Center);
        return;

        static LevelBounds? Around(IEnumerable<LevelObjectInfo> objects)
        {
            return objects.Select(info => info.Bounds).Aggregate((LevelBounds?)null, LevelBounds.Union);
        }

        // Where something was that is gone now.
        static IEnumerable<Vector3> PointsOf(IEnumerable<Change> removed)
        {
            var before = removed.Select(change => change.OldValue).ToList();
            if (before.OfType<Pose>().Cast<Pose?>().FirstOrDefault() is not { } pose)
            {
                return [];
            }

            return before.OfType<SolidShape>().Cast<SolidShape?>().FirstOrDefault() is { } shape
                ? shape.Solid.Vertices.Select(vertex => pose.ToWorld(vertex.Position).ToVector3())
                : [pose.Position];
        }
    }
}
