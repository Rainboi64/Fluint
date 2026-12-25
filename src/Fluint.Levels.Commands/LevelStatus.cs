//
// LevelStatus.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

[CommandThread(CommandThread.Caller)]
[Command("level", "Shows which levels are open, which one is current, what you can undo, your grid, the project files, and who else works here: " +
                  "what they have selected, where they point and what they look at. " +
                  "Start here. All level commands work on the current level, in metres: x points east, y up and z south.",
    Access = CommandAccess.Read)]
public sealed class LevelStatus(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null, ILevelDocuments? documents = null, IPrefabs? prefabs = null, IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<NoArguments>(workspace, prefabs, dispatcher)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var open = Workspace.Documents.Select((level, index) => new
        {
            Number = index + 1,
            File = level.Path,
            Prefab = level.IsPrefab ? true : (bool?)null,
            Objects = level.Objects().Count,
            Unsaved = level.IsModified,
            ChangedOnDisk = documents?.HasChangedOnDisk(level) ?? false,
            Current = level == Workspace.Current
        }).ToList();
        var files = project == null ? [] : LevelFiles.In(project).Select(file => file.Path).ToList();

        var prefabFiles = project == null ? [] : LevelFiles.Everywhere(project).Where(file => LevelFiles.IsPrefab(file.Name)).Select(file => file.Path).Take(100).ToList();
        var text = new StringBuilder();
        foreach (var level in open)
        {
            text.AppendLine($"{(level.Current ? "*" : " ")} {level.Number}  {level.File ?? (level.Prefab == true ? "(a prefab, never saved)" : "(never saved)")}, {level.Objects} objects{(level.Unsaved ? ", unsaved changes" : "")}{(level.ChangedOnDisk ? ", changed on disk by something else" : "")}");
        }

        text.Append(open.Count == 0 ? "No level is open; use level-new or level-open. " : "");
        text.Append($"Project folder: {Workspace.ProjectFolder} ({files.Count} levels, {prefabFiles.Count} prefabs)");
        if (Workspace.Current == null)
        {
            return Answer(new { Open = open, Workspace.ProjectFolder, Files = files, Prefabs = prefabFiles }, text.ToString());
        }

        var history = Session.History;
        // What the others have selected is often what they are talking about: "make this one higher".
        var others = Level.Sessions.Where(session => session != Session).Select(session => new
        {
            session.User,
            Kind = session.Kind.ToString().ToLowerInvariant(),
            Selected = session.SelectedObjects().Select(Level.NameOf).Take(20).ToList(),
            Pointing = Pointing.Of(session.Work, Level),
            Looking = Looking.Of(session, Workspace.Map)
        }).Concat(FromElsewhere().Select(other => new
        {
            User = other.Person.NameOf(other.IsAgent),
            Kind = other.IsAgent ? "agent" : "person",
            Selected = other.Presence.Selected.Select(id => Level.Registry.TryGetEntity(id, out var entity) ? Level.NameOf(entity) : null)
                .OfType<string>().Take(20).ToList(),
            Pointing = Pointing.Of(Level.Sharing!.WorkOf(other.Person.Number, other.IsAgent), Level),
            Looking = other.IsAgent ? null : Looking.Of(other.Presence)
        })).ToList();
        foreach (var other in others)
        {
            text.Append($"\n{other.User} ({other.Kind}) also works here{(other.Selected.Count > 0 ? $" and has selected: {string.Join(", ", other.Selected)}" : "")}.{other.Pointing}{other.Looking}");
        }

        return Answer(new
        {
            Open = open,
            Workspace.ProjectFolder,
            Files = files,
            Prefabs = prefabFiles,
            You = new
            {
                Session.User,
                Session.Grid,
                CanUndo = history.Undo.Select(step => step.Label).Reverse().Take(10),
                CanRedo = history.Redo.Select(step => step.Label).Reverse().Take(10),
                Transaction = history.Transaction?.Label
            },
            Others = others
        }, text.ToString());
    }

    // The people of a shared level who sit at another program, and their agents that have done something.
    private IEnumerable<(LevelPerson Person, bool IsAgent, LevelPresence Presence)> FromElsewhere()
    {
        return Level.Sharing is not { } sharing ? []
            : from person in sharing.People
              where person.Number != sharing.Me
              from isAgent in (bool[])[false, true]
              let presence = isAgent ? person.AgentPresence : person.Presence
              where !isAgent || presence.Pointer != null
              select (person, isAgent, presence);
    }
}
