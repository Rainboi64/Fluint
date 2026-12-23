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

namespace Fluint.Levels.Editor;

/// <summary>
///     Runs edits. It keeps no state of its own: documents, histories and open transactions are in the
///     <see cref="LevelSession" /> that every call brings along.
/// </summary>
/// <param name="queries">Describes the changed objects in results.</param>
/// <param name="packet">Only for looking up the operations at the moment they are used.</param>
/// <param name="prefabs">Keeps the content of copies up to date. Null when no loaded module does.</param>
public sealed class LevelEditor(ILevelQueries queries, ModulePacket packet, IPrefabs? prefabs = null) : ILevelEditor
{
    public IReadOnlyList<OperationInfo> GetOperations()
    {
        return Operations().OrderBy(operation => operation.Name, StringComparer.Ordinal)
            .Select(OperationCatalogue.Describe).ToList();
    }

    public IReadOnlyList<Entity> Find(LevelSession session, params IReadOnlyList<string> references)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(references);
        return new EditContext(session, Operations).FindAll(references);
    }

    public EditResult Execute(LevelSession session, object request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        var operation = OperationCatalogue.ByRequest(Operations(), request.GetType());
        return Run(session, operation.Name, context => operation.Execute(request, context));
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

        var name = "batch";
        int? current = null;
        try
        {
            using var document = Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
            {
                var (operation, request) = OperationCatalogue.Read(Operations(), root);
                name = operation.Name;
                return run(session, name, context => operation.Execute(request, context));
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
                    operation.Execute(request, context);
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

    public EditResult Edit(LevelSession session, string label, Action<IEditContext> edit)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(edit);
        return Run(session, label, edit);
    }

    public void Begin(LevelSession session, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        RequireNoTransaction(session);
        session.History.Transaction = new LevelTransaction(label);
    }

    public EditResult Commit(LevelSession session)
    {
        var transaction = RequireTransaction(session);
        session.History.Transaction = null;
        return Remember(session, transaction.Label, transaction.Changes, []);
    }

    public EditResult Rollback(LevelSession session, bool keepOpen = false)
    {
        var transaction = RequireTransaction(session);
        var (changes, kept) = Record(session, () => ChangeSet.Revert(session, transaction.Changes,
            new KeptNotes(session, KeptVerb.TakeBack, transaction.Label)));
        transaction.Changes.Clear();
        if (!keepOpen)
        {
            session.History.Transaction = null;
        }

        return Report(session, "rollback", ChangeSet.Net(changes), kept);
    }

    public EditResult Undo(LevelSession session)
    {
        return Step(session, "undo", KeptVerb.Undo, session.History.Undo, session.History.Redo);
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
    private static (Change[] Changes, T Value) Record<T>(LevelSession session, Func<T> action)
    {
        var registry = session.Document.Registry;
        // Attached only while this session's code runs, so changes always belong to the user who made them.
        using var recorder = new ChangeRecorder(registry);
        try
        {
            var value = action();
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

    // Asked for on every call and never kept: operations can be added and replaced while the program runs.
    private List<ILevelOperation> Operations()
    {
        return packet.GetInstances<ILevelOperation>().ToList();
    }

    private EditResult Run(LevelSession session, string name, Action<IEditContext> edit, string? label = null)
    {
        edit = WithinLimits(session.Document, edit);
        var context = new EditContext(session, Operations);
        var (changes, _) = Record(session, () =>
        {
            edit(context);
            return true;
        });

        if (session.History.Transaction is not { } transaction)
        {
            return Remember(session, label ?? name, changes, context.Warnings) with { Operation = name };
        }

        transaction.Changes.AddRange(changes);
        return Report(session, name, ChangeSet.Net(changes), context.Warnings);
    }

    private EditResult Remember(LevelSession session, string label, IEnumerable<Change> changes,
        IReadOnlyList<string> warnings)
    {
        var net = ChangeSet.Net(changes);
        if (net.Length > 0)
        {
            Push(session.History.Undo, new LevelUndoStep(label, net));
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
        var context = new EditContext(session, Operations, step.Changes);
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
        var net = ChangeSet.Net(step.Changes.Concat(changes));
        if (net.Length > 0)
        {
            steps.Add(new LevelUndoStep(label, net));
        }

        session.History.Redo.Clear();
        return Report(session, label, ChangeSet.Net(changes), context.Warnings);
    }

    private EditResult Step(LevelSession session, string name, KeptVerb verb, List<LevelUndoStep> from, List<LevelUndoStep> to)
    {
        RequireNoTransaction(session);
        if (from.Count == 0)
        {
            throw new LevelEditException($"nothing_to_{name}", $"There is nothing to {name}.",
                "Only your own edits are in this list.");
        }

        var step = from[^1];
        var (changes, kept) = Record(session, () => ChangeSet.Revert(session, step.Changes, new KeptNotes(session, verb, step.Label)));
        from.RemoveAt(from.Count - 1);

        // What was really changed is what the opposite direction has to take back.
        var net = ChangeSet.Net(changes);
        if (net.Length > 0)
        {
            Push(to, new LevelUndoStep(step.Label, net));
        }

        return Report(session, name, net, kept) with { Label = step.Label };
    }

    /// <summary>The edit, refused when it places more copies than a level can show. Copies that were too many before do not matter.</summary>
    private Action<IEditContext> WithinLimits(LevelDocument document, Action<IEditContext> edit)
    {
        prefabs?.Update(document);
        var before = document.Prefabs.Excess;
        return context =>
        {
            edit(context);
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
        var deleted = net.Where(change => change.Kind == ChangeKind.EntityDestroyed).Select(change => change.EntityId)
            .ToHashSet();
        var changed = net.Select(change => change.EntityId).Where(id => !created.Contains(id) && !deleted.Contains(id));

        return new EditResult
        {
            Ok = true,
            Operation = label,
            Created = Describe(created),
            Changed = Describe(changed.Distinct()),
            Deleted = net.Where(change => change.Kind == ChangeKind.ComponentRemoved
                                          && change.OldValue is ObjectName or MaterialLook && deleted.Contains(change.EntityId))
                .Select(change => new LevelObjectName(change.EntityId,
                    change.OldValue is MaterialLook look ? $"material {look.Material}" : ((ObjectName)change.OldValue!).Value))
                .OrderBy(name => name.Id).ToList(),
            Warnings = warnings.ToList(),
            InTransaction = session.History.Transaction != null
        };

        List<LevelObjectInfo> Describe(IEnumerable<StableId> ids)
        {
            return ids.Order().Select(id => document.Registry.TryGetEntity(id, out var entity)
                    ? queries.Describe(document, entity)
                    : null)
                .OfType<LevelObjectInfo>().ToList();
        }
    }
}
