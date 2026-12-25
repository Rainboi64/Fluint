//
// FileSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Finding;
using Fluint.Layer.Localization;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Finding;

/// <summary>The files of the project. Choosing one opens it, as a double click in the Files panel does.</summary>
public sealed class FileSource : MapFindSource
{
    private readonly InstancedView<IReadOnlyList<IFileOpener>> _openers;
    private readonly IVirtualFileSystem? _project;
    private (long Revision, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

    public FileSource(ModulePacket packet, ILocalizationManager texts, IVirtualFileSystem? project = null) : base(packet, texts)
    {
        _project = project;
        _openers = packet.ViewInstances<IReadOnlyList<IFileOpener>>(modules => [.. modules.OfType<IFileOpener>()]);
    }

    public override string Id => "map.files";

    public override string Title => Text("find.files", "Files");

    public override int Order => 30;

    internal override Func<FindRequest, IReadOnlyList<Found>> Look(MapWindow window)
    {
        if (_project == null)
        {
            return _ => [];
        }

        var revision = _project.Revision;
        if (_seen is { } seen && seen.Revision == revision)
        {
            return seen.Look;
        }

        var look = Look(_project, Text("find.flows", "Flows"), Text("find.scripts", "Scripts"));
        _seen = (revision, look);
        return look;
    }

    internal override Task<FoundOutcome> Choose(MapWindow window, Found found, FoundChoice choice)
    {
        if (_project?.Find(found.Id) is not { IsFolder: false } file)
        {
            return Refuse(Text("find.file_gone", "{0} is not in the project any more.", found.Title));
        }

        if (_openers.Value.FirstOrDefault(opener => opener.CanOpen(file.Path)) is { } opener)
        {
            opener.Open(file.Path, choice.By.Kind == CommandCallerKind.Agent ? choice.By.Name : MapWindow.Person);
        }
        else if (!MapFiles.CanOpen(file.Name))
        {
            return Refuse(Text("files.cannot_open", "Fluint cannot open {0}.", file.Name));
        }
        else if (choice.By.Kind == CommandCallerKind.Agent)
        {
            // Without a question that only the person could answer, and only if this agent may.
            var result = (CommandContext.Current ?? CommandContext.Detached).Run("level-open", JsonSerializer.SerializeToElement(new { level = file.Path }));
            return Task.FromResult(new FoundOutcome(result.Message ?? "", result.Status == CommandStatus.Failure));
        }
        else
        {
            window.Controller.OpenFile?.Invoke(file.Path);
        }

        return FoundOutcome.Done;
    }

    // The files are looked up by whoever searches first, on its thread: a project can have thousands of them.
    private static Func<FindRequest, IReadOnlyList<Found>> Look(IVirtualFileSystem project, string flows, string scripts)
    {
        var gate = new Lock();
        List<FileEntry>? files = null;
        return request =>
        {
            IReadOnlyList<FileEntry> all;
            lock (gate)
            {
                all = files ??= List(project, request.Stop);
            }

            return request.Best(all, file => file.Path, file => (file.Name, file.Path), (file, match) =>
            {
                var folder = FilePaths.FolderOf(file.Path);
                return new Found(file.Path, file.Name, match.Score)
                {
                    Marked = match.Marked, Icon = Icons.Of(file), Note = folder.Length == 0 ? null : folder, Group = ScriptFiles.IsScript(file.Path) ? scripts : FlowFiles.IsFlow(file.Path) ? flows : null
                };
            });
        };
    }

    private static List<FileEntry> List(IVirtualFileSystem project, CancellationToken stop)
    {
        var (all, folders) = (new List<FileEntry>(), new Stack<string>([""]));
        while (folders.TryPop(out var folder))
        {
            stop.ThrowIfCancellationRequested();
            foreach (var entry in project.List(folder))
            {
                if (entry.IsFolder)
                {
                    folders.Push(entry.Path);
                }
                else
                {
                    all.Add(entry);
                }
            }
        }

        return all;
    }
}
